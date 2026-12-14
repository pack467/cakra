using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Server.Api.Infrastructure;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Auth;
using Server.Core.Devices;
using Server.Data;
using Server.Data.Seeding;
using Shared;

namespace Server.Api.Modules.Devices;

internal static class PairingEndpoints
{
    public static IEndpointRouteBuilder MapPairingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var tokensGroup = endpoints.MapGroup("/api/pairing-tokens")
            .WithTags("Pairing");

        tokensGroup.MapGet("/", ListPairingTokensAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("ListPairingTokens")
            .Produces<IReadOnlyList<PairingTokenResponse>>(StatusCodes.Status200OK);

        tokensGroup.MapPost("/", CreatePairingTokenAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<CreatePairingTokenRequest>()
            .WithName("CreatePairingToken")
            .Produces<CreatedPairingTokenResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        tokensGroup.MapPost("/{id:guid}/revoke", RevokePairingTokenAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("RevokePairingToken")
            .Produces<PairingTokenResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapPost("/api/devices/pair", PairDeviceAsync)
            .AllowAnonymous()
            .RequireRateLimiting(DeviceConstants.PairRateLimitPolicy)
            .WithValidation<PairDeviceRequest>()
            .WithName("PairDevice")
            .WithTags("Pairing")
            .Produces<PairDeviceResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        endpoints.MapGet("/api/devices/me", GetCurrentDeviceAsync)
            .RequireAuthorization(DeviceConstants.DeviceAuthenticatedPolicy)
            .WithName("GetCurrentDevice")
            .WithTags("Devices")
            .Produces<DeviceIdentityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return endpoints;
    }

    private static async Task<IResult> ListPairingTokensAsync(
        BillingDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var tokens = await db.PairingTokens
            .AsNoTracking()
            .Include(t => t.DefaultGroup)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var response = tokens
            .Select(t => PairingTokenResponse.FromEntity(t, nowUtc, t.DefaultGroup?.Name))
            .ToList();

        return Results.Ok(response);
    }

    private static async Task<IResult> CreatePairingTokenAsync(
        CreatePairingTokenRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        string? defaultGroupName = null;
        if (request.DefaultGroupId.HasValue)
        {
            var group = await db.DeviceGroups
                .AsNoTracking()
                .Where(g => g.Id == request.DefaultGroupId.Value)
                .Select(g => new { g.Name })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (group is null)
            {
                return AuthEndpoints.ProblemResult(
                    StatusCodes.Status400BadRequest,
                    "Invalid device group.",
                    "Grup PC yang dipilih tidak ditemukan.",
                    "device_group_not_found");
            }

            defaultGroupName = group.Name;
        }

        var nowUtc = timeProvider.GetUtcNow();
        var plaintextCode = PairingCodeGenerator.GenerateCode();
        var tokenHash = DeviceSecretCrypto.ComputeSha256Hex(plaintextCode);
        var actor = httpContext.User.Identity?.Name ?? "unknown";

        var entity = new PairingToken
        {
            TokenHash = tokenHash,
            MaxUses = request.MaxUses,
            UsedCount = 0,
            Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
            DefaultGroupId = request.DefaultGroupId,
            CreatedAt = nowUtc,
            CreatedBy = actor,
            ExpiresAt = nowUtc.AddHours(request.ExpiresInHours),
        };

        db.PairingTokens.Add(entity);
        audit.Stage(
            actor,
            "devices.pairing_token_created",
            entity.Id.ToString("D"),
            new
            {
                label = entity.Label,
                maxUses = entity.MaxUses,
                expiresAtUtc = entity.ExpiresAt,
                defaultGroupId = entity.DefaultGroupId,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var dto = PairingTokenResponse.FromEntity(entity, nowUtc, defaultGroupName);
        return Results.Created(
            $"/api/pairing-tokens/{entity.Id:D}",
            new CreatedPairingTokenResponse(dto, plaintextCode));
    }

    private static async Task<IResult> RevokePairingTokenAsync(
        Guid id,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var token = await db.PairingTokens
            .Include(t => t.DefaultGroup)
            .SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (token is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Pairing token not found.",
                "Token pairing tidak ditemukan.",
                "pairing_token_not_found");
        }

        var nowUtc = timeProvider.GetUtcNow();
        if (!token.RevokedAt.HasValue)
        {
            token.RevokedAt = nowUtc;
            var actor = httpContext.User.Identity?.Name ?? "unknown";
            audit.Stage(
                actor,
                "devices.pairing_token_revoked",
                token.Id.ToString("D"),
                new { label = token.Label, usedCount = token.UsedCount, maxUses = token.MaxUses });

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Results.Ok(PairingTokenResponse.FromEntity(token, nowUtc, token.DefaultGroup?.Name));
    }

    private static async Task<IResult> PairDeviceAsync(
        PairDeviceRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        PairingCoordinator coordinator,
        IServerCertificateThumbprintProvider thumbprintProvider,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var normalizedToken = PairingCodeGenerator.NormalizeCode(request.Token);
        if (!MacAddressNormalizer.TryNormalize(request.Mac, out var normalizedMac))
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status400BadRequest,
                "Invalid MAC address.",
                "Format alamat MAC tidak valid.",
                "invalid_mac_address");
        }

        var nowUtc = timeProvider.GetUtcNow();
        var tokenHash = DeviceSecretCrypto.ComputeSha256Hex(normalizedToken);
        var trimmedHostname = request.Hostname.Trim();
        var trimmedVersion = request.ClientVersion.Trim();
        var trimmedFingerprint = request.MachineFingerprint.Trim();
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();

        using var _ = await coordinator.AcquireAsync(cancellationToken).ConfigureAwait(false);

        var tokenEntity = await db.PairingTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken)
            .ConfigureAwait(false);

        if (tokenEntity is null)
        {
            await audit.LogAsync(
                normalizedMac,
                "devices.pair_failed",
                normalizedMac,
                new { reason = "invalid_token", hostname = trimmedHostname },
                cancellationToken).ConfigureAwait(false);

            return AuthEndpoints.ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Invalid pairing token.",
                "Token pairing tidak valid.",
                "invalid_pairing_token");
        }

        if (tokenEntity.RevokedAt.HasValue)
        {
            await audit.LogAsync(
                normalizedMac,
                "devices.pair_failed",
                tokenEntity.Id.ToString("D"),
                new { reason = "token_revoked", mac = normalizedMac },
                cancellationToken).ConfigureAwait(false);

            return AuthEndpoints.ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Pairing token revoked.",
                "Token pairing telah dicabut.",
                "pairing_token_revoked");
        }

        if (tokenEntity.ExpiresAt <= nowUtc)
        {
            await audit.LogAsync(
                normalizedMac,
                "devices.pair_failed",
                tokenEntity.Id.ToString("D"),
                new { reason = "token_expired", mac = normalizedMac },
                cancellationToken).ConfigureAwait(false);

            return AuthEndpoints.ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Pairing token expired.",
                "Token pairing telah kedaluwarsa.",
                "pairing_token_expired");
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Atomic quota claim prevents concurrent requests from exceeding MaxUses on SQLite & PostgreSQL.
        var claimedRows = await db.PairingTokens
            .Where(t => t.Id == tokenEntity.Id && t.RevokedAt == null && t.UsedCount < t.MaxUses)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.UsedCount, t => t.UsedCount + 1)
                    .SetProperty(t => t.UsedAt, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);

        if (claimedRows == 0)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            await audit.LogAsync(
                normalizedMac,
                "devices.pair_failed",
                tokenEntity.Id.ToString("D"),
                new { reason = "token_exhausted", mac = normalizedMac },
                cancellationToken).ConfigureAwait(false);

            return AuthEndpoints.ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Pairing token exhausted.",
                "Kuota pemakaian token pairing sudah habis.",
                "pairing_token_exhausted");
        }

        var deviceSecret = DeviceSecretCrypto.GenerateDeviceSecret();
        var secretHash = DeviceSecretCrypto.ComputeSha256Hex(deviceSecret);

        var existingByMac = await db.Devices
            .SingleOrDefaultAsync(d => d.Mac == normalizedMac, cancellationToken)
            .ConfigureAwait(false);

        Device device;
        bool isRePaired;
        bool cloneDetected = false;
        Guid? clonedFromDeviceId = null;

        if (existingByMac is not null)
        {
            device = existingByMac;
            device.Hostname = trimmedHostname;
            device.MachineFingerprint = trimmedFingerprint;
            device.ClientVersion = trimmedVersion;
            device.Ip = remoteIp;
            device.TokenHash = secretHash;
            device.RevokedAt = null;
            device.LastSeenAt = nowUtc;
            isRePaired = true;
        }
        else
        {
            clonedFromDeviceId = await db.Devices
                .AsNoTracking()
                .Where(d => d.MachineFingerprint == trimmedFingerprint && d.Mac != normalizedMac)
                .Select(d => (Guid?)d.Id)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            cloneDetected = clonedFromDeviceId.HasValue;

            var initialGroupId = await ResolveInitialGroupIdAsync(db, tokenEntity.DefaultGroupId, cancellationToken)
                .ConfigureAwait(false);
            var initialName = await ResolveInitialDeviceNameAsync(db, trimmedHostname, normalizedMac, cloneDetected, cancellationToken)
                .ConfigureAwait(false);

            device = new Device
            {
                Name = initialName,
                Hostname = trimmedHostname,
                Mac = normalizedMac,
                MachineFingerprint = trimmedFingerprint,
                Ip = remoteIp,
                GroupId = initialGroupId,
                TokenHash = secretHash,
                Status = DeviceStatus.Offline,
                ClientVersion = trimmedVersion,
                CreatedAt = nowUtc,
                LastSeenAt = nowUtc,
            };

            db.Devices.Add(device);
            isRePaired = false;
        }

        audit.Stage(
            device.Id.ToString("D"),
            "devices.paired",
            device.Id.ToString("D"),
            new
            {
                mac = device.Mac,
                hostname = device.Hostname,
                clientVersion = device.ClientVersion,
                isRePaired,
                cloneDetected,
                clonedFromDeviceId,
                pairingTokenId = tokenEntity.Id,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        var thumbprint = thumbprintProvider.GetThumbprint(httpContext);
        return Results.Ok(new PairDeviceResponse(
            DeviceId: device.Id,
            DeviceSecret: deviceSecret,
            ServerCertThumbprint: thumbprint,
            IsRePaired: isRePaired,
            CloneDetected: cloneDetected));
    }

    private static async Task<IResult> GetCurrentDeviceAsync(
        HttpContext httpContext,
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var rawId = httpContext.User.FindFirst(DeviceConstants.DeviceIdClaim)?.Value;
        if (!Guid.TryParse(rawId, out var deviceId))
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Device authentication required.",
                "Identitas perangkat tidak valid.",
                "device_unauthorized");
        }

        var device = await db.Devices
            .AsNoTracking()
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
            .ConfigureAwait(false);

        if (device is null || device.RevokedAt.HasValue || string.IsNullOrWhiteSpace(device.TokenHash))
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Device authentication required.",
                "Perangkat tidak aktif atau telah dicabut.",
                "device_unauthorized");
        }

        return Results.Ok(new DeviceIdentityResponse(
            DeviceId: device.Id,
            Name: device.Name,
            Mac: device.Mac,
            GroupId: device.GroupId,
            GroupName: device.Group?.Name,
            PcClass: device.Group?.PcClass,
            Status: device.Status));
    }

    private static async Task<Guid?> ResolveInitialGroupIdAsync(
        BillingDbContext db,
        Guid? tokenDefaultGroupId,
        CancellationToken cancellationToken)
    {
        if (tokenDefaultGroupId.HasValue
            && await db.DeviceGroups.AsNoTracking().AnyAsync(g => g.Id == tokenDefaultGroupId.Value, cancellationToken).ConfigureAwait(false))
        {
            return tokenDefaultGroupId.Value;
        }

        var seededExists = await db.DeviceGroups
            .AsNoTracking()
            .AnyAsync(g => g.Id == BillingDataSeeder.DefaultDeviceGroupId, cancellationToken)
            .ConfigureAwait(false);

        return seededExists ? BillingDataSeeder.DefaultDeviceGroupId : null;
    }

    private static async Task<string> ResolveInitialDeviceNameAsync(
        BillingDbContext db,
        string hostname,
        string normalizedMac,
        bool cloneDetected,
        CancellationToken cancellationToken)
    {
        if (!cloneDetected)
        {
            return hostname;
        }

        var nameCollision = await db.Devices
            .AsNoTracking()
            .AnyAsync(d => d.Name == hostname, cancellationToken)
            .ConfigureAwait(false);

        if (!nameCollision)
        {
            return hostname;
        }

        var macSuffix = normalizedMac.Replace(":", string.Empty, StringComparison.Ordinal)[^4..];
        var suffix = $" ({macSuffix})";
        var maxBase = 100 - suffix.Length;
        var baseName = hostname.Length <= maxBase ? hostname : hostname[..maxBase];
        return baseName + suffix;
    }
}
