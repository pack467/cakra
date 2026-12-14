using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Devices;
using Server.Api.Modules.Members;
using Server.Api.Modules.Pricing;
using Server.Core.Devices;
using Server.Core.Sessions;
using Server.Data;
using Server.Pricing;
using Shared;
using Shared.Protocol;

namespace Server.Api.Modules.Sessions;

public sealed partial class SessionService : ISessionService
{
    public const long TenMinuteWarningThresholdSeconds = 600;
    public const long OneMinuteWarningThresholdSeconds = 60;

    private readonly BillingDbContext db;
    private readonly IPricingEngine pricingEngine;
    private readonly IPricingContextLoader pricingLoader;
    private readonly IWalletService walletService;
    private readonly ICommandDispatcher commandDispatcher;
    private readonly IDashboardNotifier dashboardNotifier;
    private readonly IAuditLogger auditLogger;
    private readonly ServerOptions serverOptions;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<SessionService> logger;

    public SessionService(
        BillingDbContext db,
        IPricingEngine pricingEngine,
        IPricingContextLoader pricingLoader,
        IWalletService walletService,
        ICommandDispatcher commandDispatcher,
        IDashboardNotifier dashboardNotifier,
        IAuditLogger auditLogger,
        IOptions<ServerOptions> serverOptions,
        TimeProvider timeProvider,
        ILogger<SessionService> logger)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(pricingEngine);
        ArgumentNullException.ThrowIfNull(pricingLoader);
        ArgumentNullException.ThrowIfNull(walletService);
        ArgumentNullException.ThrowIfNull(commandDispatcher);
        ArgumentNullException.ThrowIfNull(dashboardNotifier);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(serverOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.db = db;
        this.pricingEngine = pricingEngine;
        this.pricingLoader = pricingLoader;
        this.walletService = walletService;
        this.commandDispatcher = commandDispatcher;
        this.dashboardNotifier = dashboardNotifier;
        this.auditLogger = auditLogger;
        this.serverOptions = serverOptions.Value;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async Task<IReadOnlyList<SessionDto>> ListSessionsAsync(
        bool activeOnly = false,
        Guid? deviceId = null,
        Guid? memberId = null,
        CancellationToken cancellationToken = default)
    {
        var query = db.Sessions
            .AsNoTracking()
            .Include(s => s.Segments)
            .AsQueryable();

        if (activeOnly)
        {
            query = query.Where(s => s.Status != SessionStatus.Closed);
        }

        if (deviceId.HasValue)
        {
            query = query.Where(s => s.DeviceId == deviceId.Value);
        }

        if (memberId.HasValue)
        {
            query = query.Where(s => s.MemberId == memberId.Value);
        }

        var sessions = await query
            .OrderByDescending(s => s.StartedAt)
            .Take(200)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var nowUtc = timeProvider.GetUtcNow();
        var deviceNames = await db.Devices
            .AsNoTracking()
            .ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken)
            .ConfigureAwait(false);

        var result = new List<SessionDto>(sessions.Count);
        foreach (var session in sessions)
        {
            var metrics = await ComputeLiveMetricsAsync(session, nowUtc, cancellationToken).ConfigureAwait(false);
            var devName = deviceNames.GetValueOrDefault(session.DeviceId, string.Empty);
            result.Add(MapDto(session, devName, metrics));
        }

        return result;
    }

    public async Task<SessionDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .AsNoTracking()
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false);

        if (session is null)
        {
            return null;
        }

        var deviceName = await db.Devices
            .AsNoTracking()
            .Where(d => d.Id == session.DeviceId)
            .Select(d => d.Name)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) ?? string.Empty;

        var metrics = await ComputeLiveMetricsAsync(session, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return MapDto(session, deviceName, metrics);
    }

    public async Task<SessionDto> StartSessionAsync(
        StartSessionRequest request,
        string actor,
        Guid? operatorId,
        bool dispatchCommandsInBackground = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var nowUtc = timeProvider.GetUtcNow();
        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == request.DeviceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Device '{request.DeviceId}' was not found.");

        if (device.RevokedAt.HasValue)
        {
            throw new SessionConflictException($"Device '{device.Name}' is revoked and cannot start a session.");
        }

        var hasActiveOnDevice = await db.Sessions
            .AsNoTracking()
            .AnyAsync(s => s.DeviceId == device.Id && s.Status != SessionStatus.Closed, cancellationToken)
            .ConfigureAwait(false);
        if (hasActiveOnDevice)
        {
            throw new SessionConflictException($"Device '{device.Name}' already has an active session.");
        }

        MemberAuthInfo? memberInfo = null;
        Money? memberBalance = null;
        if (request.Type == SessionType.Member)
        {
            if (!request.MemberId.HasValue)
            {
                throw new SessionRuleException("Member session requires a valid memberId.");
            }

            memberInfo = await walletService.GetMemberInfoAsync(request.MemberId.Value, cancellationToken).ConfigureAwait(false)
                ?? throw new SessionNotFoundException($"Member '{request.MemberId.Value}' was not found.");
            if (!memberInfo.IsActive)
            {
                throw new SessionRuleException($"Member '{memberInfo.Username}' is inactive.");
            }

            var memberHasSession = await db.Sessions
                .AsNoTracking()
                .AnyAsync(s => s.MemberId == memberInfo.MemberId && s.Status != SessionStatus.Closed, cancellationToken)
                .ConfigureAwait(false);
            if (memberHasSession)
            {
                throw new SessionConflictException($"Member '{memberInfo.Username}' already has an active session on another device.");
            }

            memberBalance = (await walletService.GetBalanceAsync(memberInfo.MemberId, cancellationToken).ConfigureAwait(false))?.Balance
                ?? Money.Zero;
        }

        var pcClass = device.Group?.PcClass ?? PcClass.Regular;
        var profileId = device.Group?.PricingProfileId;
        var pricingContext = await pricingLoader
            .TryBuildContextAsync(profileId, pcClass, memberInfo?.LevelName, memberInfo?.DiscountPercent ?? 0, cancellationToken)
            .ConfigureAwait(false);

        // Mandatory Stage 11 rule: reject missing tariff for PC class (e.g., Console) upfront with 422.
        pricingLoader.EnsureTariffAvailable(pricingContext, pcClass, profileId, nowUtc);

        var prepaidCredit = Money.Zero;
        if (request.Type == SessionType.PrepaidGuest)
        {
            if (request.PrepaidAmount.HasValue)
            {
                prepaidCredit = request.PrepaidAmount.Value;
                var affordable = pricingEngine.RemainingFor(pricingContext!, prepaidCredit, nowUtc);
                if (!affordable.IsUnlimited && affordable.Duration <= TimeSpan.Zero)
                {
                    throw new SessionRuleException("Prepaid amount is insufficient for the minimum billable duration on this PC.");
                }
            }
            else if (request.DurationMinutes.HasValue)
            {
                var quote = pricingEngine.Estimate(pricingContext!, nowUtc, nowUtc.AddMinutes(request.DurationMinutes.Value));
                prepaidCredit = quote.Total;
            }
            else
            {
                throw new SessionRuleException("PrepaidGuest session requires either prepaidAmount or durationMinutes.");
            }
        }
        else if (request.Type == SessionType.Member)
        {
            var minUnitCost = pricingLoader.EstimateMinimumUnitCost(pricingContext!, nowUtc);
            var affordable = pricingEngine.RemainingFor(pricingContext!, memberBalance!.Value, nowUtc);
            if (memberBalance.Value < minUnitCost || (!affordable.IsUnlimited && affordable.Duration <= TimeSpan.Zero))
            {
                throw new SessionRuleException("Saldo member tidak mencukupi untuk minimal 1 unit pemakaian.");
            }
        }

        var session = new Session
        {
            DeviceId = device.Id,
            MemberId = memberInfo?.MemberId,
            Type = request.Type,
            Status = SessionStatus.Active,
            StartedAt = nowUtc,
            LastSeenAt = nowUtc,
            PrepaidCredit = prepaidCredit,
            Charged = Money.Zero,
            StartedByOperatorId = operatorId,
            PostpaidStatus = request.Type == SessionType.PostpaidGuest
                ? PostpaidBillingStatus.PendingPayment
                : PostpaidBillingStatus.NotApplicable,
        };

        session.Segments.Add(new SessionSegment
        {
            SessionId = session.Id,
            Sequence = 1,
            DeviceId = device.Id,
            PcClass = pcClass,
            PricingProfileId = profileId,
            StartedAt = nowUtc,
            IsBillable = true,
            Kind = SessionSegmentKind.Active,
            Charged = Money.Zero,
        });

        var initialMetrics = ComputeMetricsWithContext(session, pricingContext, memberBalance, memberInfo?.Name, nowUtc);

        var targetDeviceStatus = initialMetrics.RemainingSeconds is <= TenMinuteWarningThresholdSeconds
            ? DeviceStatus.Expiring
            : DeviceStatus.InUse;
        if (device.Status != DeviceStatus.Tamper)
        {
            device.Status = targetDeviceStatus;
        }

        db.Sessions.Add(session);
        auditLogger.Stage(
            actor,
            "sessions.started",
            session.Id.ToString("D"),
            new
            {
                deviceId = device.Id,
                deviceName = device.Name,
                type = session.Type.ToString(),
                memberId = session.MemberId,
                prepaidCreditRupiah = session.PrepaidCredit.Rupiah,
                pcClass = pcClass.ToString(),
                operatorId,
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsSessionUniqueConstraintViolation(ex))
        {
            throw new SessionConflictException("Another active session already exists for this device or member.", ex);
        }

        var sessionInfo = BuildSessionInfo(session, initialMetrics);
        var startCommand = new SessionStart(Guid.CreateVersion7(), nowUtc, sessionInfo);
        await DispatchCommandAsync(device.Id, startCommand, dispatchCommandsInBackground, cancellationToken).ConfigureAwait(false);

        await NotifyDashboardSessionAndDeviceAsync(session, device, nowUtc, cancellationToken).ConfigureAwait(false);
        return MapDto(session, device.Name, initialMetrics);
    }

    public async Task<SessionDto> ExtendSessionAsync(
        Guid sessionId,
        ExtendSessionRequest request,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var nowUtc = timeProvider.GetUtcNow();
        var session = await db.Sessions
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Session '{sessionId}' was not found.");

        if (session.Status == SessionStatus.Closed)
        {
            throw new SessionConflictException("Cannot extend a closed session.");
        }

        if (session.Type != SessionType.PrepaidGuest)
        {
            throw new SessionRuleException("Only PrepaidGuest sessions can be extended via ExtendSession. Member sessions use wallet top-up.");
        }

        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == session.DeviceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Device '{session.DeviceId}' was not found.");

        var pcClass = device.Group?.PcClass ?? PcClass.Regular;
        var profileId = device.Group?.PricingProfileId;
        var pricingContext = await pricingLoader
            .TryBuildContextAsync(profileId, pcClass, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        pricingLoader.EnsureTariffAvailable(pricingContext, pcClass, profileId, nowUtc);

        Money addedCredit;
        if (request.AdditionalAmount.HasValue)
        {
            addedCredit = request.AdditionalAmount.Value;
        }
        else if (request.AdditionalMinutes.HasValue)
        {
            addedCredit = pricingEngine.Estimate(pricingContext!, nowUtc, nowUtc.AddMinutes(request.AdditionalMinutes.Value)).Total;
        }
        else
        {
            throw new SessionRuleException("ExtendSession requires either additionalAmount or additionalMinutes.");
        }

        session.PrepaidCredit += addedCredit;
        var metrics = ComputeMetricsWithContext(session, pricingContext, null, null, nowUtc);

        if (metrics.RemainingSeconds is null or > TenMinuteWarningThresholdSeconds)
        {
            session.TenMinuteWarningSent = false;
            session.OneMinuteWarningSent = false;
            if (device.Status == DeviceStatus.Expiring)
            {
                device.Status = DeviceStatus.InUse;
            }
        }
        else if (metrics.RemainingSeconds > OneMinuteWarningThresholdSeconds)
        {
            session.OneMinuteWarningSent = false;
        }

        auditLogger.Stage(
            actor,
            "sessions.extended",
            session.Id.ToString("D"),
            new
            {
                deviceId = device.Id,
                addedCreditRupiah = addedCredit.Rupiah,
                totalPrepaidCreditRupiah = session.PrepaidCredit.Rupiah,
                remainingSeconds = metrics.RemainingSeconds,
                operatorId,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var extendCmd = new SessionExtended(Guid.CreateVersion7(), nowUtc, BuildSessionInfo(session, metrics));
        await DispatchCommandAsync(device.Id, extendCmd, dispatchInBackground: false, cancellationToken).ConfigureAwait(false);
        await NotifyDashboardSessionAndDeviceAsync(session, device, nowUtc, cancellationToken).ConfigureAwait(false);

        return MapDto(session, device.Name, metrics);
    }

    public async Task<SessionDto> MoveSessionAsync(
        Guid sessionId,
        Guid targetDeviceId,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var session = await db.Sessions
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Session '{sessionId}' was not found.");

        if (session.Status == SessionStatus.Closed)
        {
            throw new SessionConflictException("Cannot move a closed session.");
        }

        if (session.DeviceId == targetDeviceId)
        {
            throw new SessionRuleException("Target device must be different from the current device.");
        }

        var fromDevice = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == session.DeviceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Source device '{session.DeviceId}' was not found.");

        var toDevice = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == targetDeviceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Target device '{targetDeviceId}' was not found.");

        if (toDevice.RevokedAt.HasValue)
        {
            throw new SessionConflictException($"Target device '{toDevice.Name}' is revoked.");
        }

        var targetBusy = await db.Sessions
            .AsNoTracking()
            .AnyAsync(s => s.DeviceId == targetDeviceId && s.Status != SessionStatus.Closed, cancellationToken)
            .ConfigureAwait(false);
        if (targetBusy)
        {
            throw new SessionConflictException($"Target device '{toDevice.Name}' already has an active session.");
        }

        MemberAuthInfo? memberInfo = null;
        Money? memberBalance = null;
        if (session.MemberId.HasValue)
        {
            memberInfo = await walletService.GetMemberInfoAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false);
            memberBalance = (await walletService.GetBalanceAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false))?.Balance
                ?? Money.Zero;
        }

        // Mandatory Stage 11 rule: validate target PC class tariff before moving (reject Console without tariff -> 422).
        var toPcClass = toDevice.Group?.PcClass ?? PcClass.Regular;
        var toProfileId = toDevice.Group?.PricingProfileId;
        var toContext = await pricingLoader
            .TryBuildContextAsync(toProfileId, toPcClass, memberInfo?.LevelName, memberInfo?.DiscountPercent ?? 0, cancellationToken)
            .ConfigureAwait(false);
        pricingLoader.EnsureTariffAvailable(toContext, toPcClass, toProfileId, nowUtc);

        // Close open segment on the old device and lock in its price using the OLD segment's PC class & profile.
        var openSegment = GetOpenSegment(session);
        if (openSegment is not null)
        {
            await CloseSegmentAsync(session, openSegment, nowUtc, memberInfo, actor, cancellationToken).ConfigureAwait(false);
        }

        var nextSequence = session.Segments.Count == 0 ? 1 : session.Segments.Max(s => s.Sequence) + 1;
        session.DeviceId = toDevice.Id;
        session.LastSeenAt = nowUtc;

        if (session.Status == SessionStatus.Active)
        {
            session.Segments.Add(new SessionSegment
            {
                SessionId = session.Id,
                Sequence = nextSequence,
                DeviceId = toDevice.Id,
                PcClass = toPcClass,
                PricingProfileId = toProfileId,
                StartedAt = nowUtc,
                IsBillable = true,
                Kind = SessionSegmentKind.Active,
                Charged = Money.Zero,
            });
        }
        else if (session.Status == SessionStatus.Paused)
        {
            session.Segments.Add(new SessionSegment
            {
                SessionId = session.Id,
                Sequence = nextSequence,
                DeviceId = toDevice.Id,
                PcClass = toPcClass,
                PricingProfileId = toProfileId,
                StartedAt = nowUtc,
                IsBillable = false,
                Kind = SessionSegmentKind.Paused,
                Charged = Money.Zero,
            });
        }

        var metrics = ComputeMetricsWithContext(session, toContext, memberBalance, memberInfo?.Name, nowUtc);

        if (fromDevice.Status is DeviceStatus.InUse or DeviceStatus.Expiring)
        {
            fromDevice.Status = DeviceStatus.Locked;
        }

        if (toDevice.Status != DeviceStatus.Tamper)
        {
            toDevice.Status = metrics.RemainingSeconds is <= TenMinuteWarningThresholdSeconds
                ? DeviceStatus.Expiring
                : DeviceStatus.InUse;
        }

        auditLogger.Stage(
            actor,
            "sessions.moved",
            session.Id.ToString("D"),
            new
            {
                fromDeviceId = fromDevice.Id,
                fromDeviceName = fromDevice.Name,
                toDeviceId = toDevice.Id,
                toDeviceName = toDevice.Name,
                toPcClass = toPcClass.ToString(),
                operatorId,
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsSessionUniqueConstraintViolation(ex))
        {
            throw new SessionConflictException($"Target device '{toDevice.Name}' already has an active session.", ex);
        }

        // End & lock old device, start on target device.
        await DispatchCommandAsync(fromDevice.Id, new SessionEnd(Guid.CreateVersion7(), nowUtc, session.Id), false, cancellationToken).ConfigureAwait(false);
        await DispatchCommandAsync(fromDevice.Id, new Shared.Protocol.Lock(Guid.CreateVersion7(), nowUtc), false, cancellationToken).ConfigureAwait(false);
        await DispatchCommandAsync(toDevice.Id, new SessionStart(Guid.CreateVersion7(), nowUtc, BuildSessionInfo(session, metrics)), false, cancellationToken).ConfigureAwait(false);

        await dashboardNotifier.NotifyDeviceStatusChangedAsync(
            new DeviceStatusChangedEvent(fromDevice.Id, fromDevice.Name, fromDevice.Status, fromDevice.LastSeenAt, nowUtc),
            cancellationToken).ConfigureAwait(false);
        await NotifyDashboardSessionAndDeviceAsync(session, toDevice, nowUtc, cancellationToken).ConfigureAwait(false);

        return MapDto(session, toDevice.Name, metrics);
    }

    public async Task<SessionDto> PauseSessionAsync(
        Guid sessionId,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var session = await db.Sessions
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Session '{sessionId}' was not found.");

        if (session.Status != SessionStatus.Active)
        {
            throw new SessionConflictException($"Only Active sessions can be paused (current status: {session.Status}).");
        }

        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == session.DeviceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Device '{session.DeviceId}' was not found.");

        var memberInfo = session.MemberId.HasValue
            ? await walletService.GetMemberInfoAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false)
            : null;

        var openSegment = GetOpenSegment(session);
        if (openSegment is not null)
        {
            await CloseSegmentAsync(session, openSegment, nowUtc, memberInfo, actor, cancellationToken).ConfigureAwait(false);
        }

        var nextSequence = session.Segments.Count == 0 ? 1 : session.Segments.Max(s => s.Sequence) + 1;
        session.Segments.Add(new SessionSegment
        {
            SessionId = session.Id,
            Sequence = nextSequence,
            DeviceId = device.Id,
            PcClass = device.Group?.PcClass ?? PcClass.Regular,
            PricingProfileId = device.Group?.PricingProfileId,
            StartedAt = nowUtc,
            IsBillable = false,
            Kind = SessionSegmentKind.Paused,
            Charged = Money.Zero,
            Notes = "paused_by_operator",
        });

        session.Status = SessionStatus.Paused;
        session.LastSeenAt = nowUtc;

        auditLogger.Stage(actor, "sessions.paused", session.Id.ToString("D"), new { deviceId = device.Id, operatorId });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var metrics = await ComputeLiveMetricsAsync(session, nowUtc, cancellationToken).ConfigureAwait(false);
        await NotifyDashboardSessionAndDeviceAsync(session, device, nowUtc, cancellationToken).ConfigureAwait(false);
        return MapDto(session, device.Name, metrics);
    }

    public async Task<SessionDto> ResumeSessionAsync(
        Guid sessionId,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var session = await db.Sessions
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Session '{sessionId}' was not found.");

        if (session.Status != SessionStatus.Paused)
        {
            throw new SessionConflictException($"Only Paused sessions can be resumed (current status: {session.Status}).");
        }

        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == session.DeviceId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Device '{session.DeviceId}' was not found.");

        var openSegment = GetOpenSegment(session);
        if (openSegment is not null)
        {
            openSegment.EndedAt = nowUtc >= openSegment.StartedAt ? nowUtc : openSegment.StartedAt;
        }

        var nextSequence = session.Segments.Count == 0 ? 1 : session.Segments.Max(s => s.Sequence) + 1;
        session.Segments.Add(new SessionSegment
        {
            SessionId = session.Id,
            Sequence = nextSequence,
            DeviceId = device.Id,
            PcClass = device.Group?.PcClass ?? PcClass.Regular,
            PricingProfileId = device.Group?.PricingProfileId,
            StartedAt = nowUtc,
            IsBillable = true,
            Kind = SessionSegmentKind.Active,
            Charged = Money.Zero,
        });

        session.Status = SessionStatus.Active;
        session.LastSeenAt = nowUtc;

        auditLogger.Stage(actor, "sessions.resumed", session.Id.ToString("D"), new { deviceId = device.Id, operatorId });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var metrics = await ComputeLiveMetricsAsync(session, nowUtc, cancellationToken).ConfigureAwait(false);
        await DispatchCommandAsync(device.Id, new SessionExtended(Guid.CreateVersion7(), nowUtc, BuildSessionInfo(session, metrics)), false, cancellationToken).ConfigureAwait(false);
        await NotifyDashboardSessionAndDeviceAsync(session, device, nowUtc, cancellationToken).ConfigureAwait(false);
        return MapDto(session, device.Name, metrics);
    }

    public async Task<SessionDto> EndSessionAsync(
        Guid sessionId,
        SessionEndReason reason,
        string actor,
        Guid? operatorId,
        DateTimeOffset? explicitEndedAtUtc = null,
        bool dispatchCommandsInBackground = false,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var session = await db.Sessions
            .Include(s => s.Segments)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new SessionNotFoundException($"Session '{sessionId}' was not found.");

        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == session.DeviceId, cancellationToken)
            .ConfigureAwait(false);
        var deviceName = device?.Name ?? string.Empty;

        if (session.Status == SessionStatus.Closed)
        {
            var closedMetrics = await ComputeLiveMetricsAsync(session, nowUtc, cancellationToken).ConfigureAwait(false);
            return MapDto(session, deviceName, closedMetrics);
        }

        var effectiveEndUtc = explicitEndedAtUtc
            ?? (reason == SessionEndReason.PowerLoss ? session.LastSeenAt : nowUtc);

        var memberInfo = session.MemberId.HasValue
            ? await walletService.GetMemberInfoAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false)
            : null;

        var hadPricingAnomaly = false;
        Money? finalWalletBalance = null;
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var tx = ownsTransaction
            ? await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;

        // Close any open segment safely (never fail closing even if pricing rule was removed mid-session!).
        var openSegment = GetOpenSegment(session);
        if (openSegment is not null)
        {
            hadPricingAnomaly = await CloseSegmentAsync(session, openSegment, effectiveEndUtc, memberInfo, actor, cancellationToken)
                .ConfigureAwait(false);
        }

        // Legacy fallback if a session row had no segments (e.g. seeded directly in tests).
        var totalCharged = Money.Zero;
        if (session.Segments.Count > 0)
        {
            foreach (var seg in session.Segments.Where(s => s.IsBillable))
            {
                totalCharged += seg.Charged;
            }
        }
        else if (device is not null && effectiveEndUtc > session.StartedAt)
        {
            var fallback = await TryPriceIntervalSafelyAsync(
                session,
                device.Group?.PricingProfileId,
                device.Group?.PcClass ?? PcClass.Regular,
                session.StartedAt,
                effectiveEndUtc,
                memberInfo,
                actor,
                cancellationToken).ConfigureAwait(false);
            totalCharged = fallback.Charged;
            hadPricingAnomaly |= fallback.HadAnomaly;
        }

        if (session.Type == SessionType.PrepaidGuest && session.PrepaidCredit > Money.Zero && totalCharged > session.PrepaidCredit)
        {
            totalCharged = session.PrepaidCredit;
        }

        if (session.Type == SessionType.Member && session.MemberId.HasValue)
        {
            var chargeResult = await walletService
                .ChargeSessionAsync(session.MemberId.Value, session.Id, totalCharged, actor, operatorId, cancellationToken)
                .ConfigureAwait(false);
            session.Charged = chargeResult.ChargedAmount;
            finalWalletBalance = chargeResult.RemainingBalance;
        }
        else
        {
            session.Charged = totalCharged;
        }

        if (session.Type == SessionType.PostpaidGuest)
        {
            session.PostpaidStatus = session.Charged > Money.Zero
                ? PostpaidBillingStatus.PendingPayment
                : PostpaidBillingStatus.Paid;
        }

        session.Status = SessionStatus.Closed;
        session.EndedAt = effectiveEndUtc;
        session.EndReason = reason;
        session.EndedByOperatorId = operatorId;
        if (hadPricingAnomaly)
        {
            session.PricingAnomalyFlagged = true;
        }

        if (device is not null && device.Status is DeviceStatus.InUse or DeviceStatus.Expiring)
        {
            device.Status = DeviceStatus.Locked;
        }

        auditLogger.Stage(
            actor,
            "sessions.ended",
            session.Id.ToString("D"),
            new
            {
                deviceId = session.DeviceId,
                memberId = session.MemberId,
                type = session.Type.ToString(),
                reason = reason.ToString(),
                startedAtUtc = session.StartedAt,
                endedAtUtc = session.EndedAt,
                chargedRupiah = session.Charged.Rupiah,
                postpaidStatus = session.PostpaidStatus.ToString(),
                pricingAnomalyFlagged = session.PricingAnomalyFlagged,
                operatorId,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (hadPricingAnomaly)
        {
            await dashboardNotifier.NotifyAlertRaisedAsync(
                new AlertRaisedEvent(
                    session.DeviceId,
                    "Warning",
                    "PricingTariffMissing",
                    $"Session '{session.Id:D}' closed safely with pricing anomaly because tariff for its PC class was unavailable.",
                    nowUtc),
                cancellationToken).ConfigureAwait(false);
        }

        if (device is not null)
        {
            await DispatchCommandAsync(device.Id, new SessionEnd(Guid.CreateVersion7(), nowUtc, session.Id), dispatchCommandsInBackground, cancellationToken).ConfigureAwait(false);
            await DispatchCommandAsync(device.Id, new Shared.Protocol.Lock(Guid.CreateVersion7(), nowUtc), dispatchCommandsInBackground, cancellationToken).ConfigureAwait(false);
            await NotifyDashboardSessionAndDeviceAsync(session, device, nowUtc, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await dashboardNotifier.NotifySessionChangedAsync(
                new SessionChangedEvent(session.Id, session.DeviceId, session.Status, nowUtc),
                cancellationToken).ConfigureAwait(false);
        }

        var metrics = new SessionLiveMetrics(0, finalWalletBalance, memberInfo?.Name, session.Charged);
        return MapDto(session, deviceName, metrics);
    }

    public async Task<SessionLiveMetrics> ComputeLiveMetricsAsync(
        Session session,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        MemberAuthInfo? memberInfo = null;
        Money? memberBalance = null;
        if (session.MemberId.HasValue)
        {
            memberInfo = await walletService.GetMemberInfoAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false);
            memberBalance = (await walletService.GetBalanceAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false))?.Balance
                ?? Money.Zero;
        }

        if (session.Status == SessionStatus.Closed)
        {
            return new SessionLiveMetrics(0, memberBalance, memberInfo?.Name, session.Charged);
        }

        var openSegment = GetOpenSegment(session);
        PricingContext? activeCtx = null;
        if (openSegment is not null)
        {
            activeCtx = await pricingLoader
                .TryBuildContextAsync(openSegment.PricingProfileId, openSegment.PcClass, memberInfo?.LevelName, memberInfo?.DiscountPercent ?? 0, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var devPricing = await pricingLoader
                .LoadForDeviceAsync(session.DeviceId, memberInfo?.LevelName, memberInfo?.DiscountPercent ?? 0, cancellationToken)
                .ConfigureAwait(false);
            activeCtx = devPricing?.Context;
        }

        return ComputeMetricsWithContext(session, activeCtx, memberBalance, memberInfo?.Name, nowUtc);
    }

    public async Task<SessionInfo?> RecoverOrBuildSessionInfoAsync(
        Guid deviceId,
        DateTimeOffset nowUtc,
        bool dispatchSessionStartOnRecover,
        CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions
            .Include(s => s.Segments)
            .Where(s => s.DeviceId == deviceId && s.Status != SessionStatus.Closed)
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (session is null)
        {
            return null;
        }

        var recovered = false;
        if (session.Status == SessionStatus.Recovering)
        {
            var outageGap = nowUtc - session.LastSeenAt;
            var recoveryWindow = TimeSpan.FromMinutes(serverOptions.RecoveryWindowMinutes);
            if (outageGap > recoveryWindow)
            {
                // Outside recovery window -> close immediately at last_seen_at so outage time is never billed.
                await EndSessionAsync(
                    session.Id,
                    SessionEndReason.PowerLoss,
                    actor: "system:recovery",
                    operatorId: null,
                    explicitEndedAtUtc: session.LastSeenAt,
                    dispatchCommandsInBackground: true,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return null;
            }

            // Inside recovery window (<= 3 min) -> record non-billable RecoveryGap and resume!
            var device = await db.Devices
                .Include(d => d.Group)
                .SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
                .ConfigureAwait(false);

            var pcClass = device?.Group?.PcClass ?? PcClass.Regular;
            var profileId = device?.Group?.PricingProfileId;
            var gapStart = session.LastSeenAt;
            var nextSeq = session.Segments.Count == 0 ? 1 : session.Segments.Max(s => s.Sequence) + 1;

            if (nowUtc > gapStart)
            {
                session.Segments.Add(new SessionSegment
                {
                    SessionId = session.Id,
                    Sequence = nextSeq++,
                    DeviceId = deviceId,
                    PcClass = pcClass,
                    PricingProfileId = profileId,
                    StartedAt = gapStart,
                    EndedAt = nowUtc,
                    IsBillable = false,
                    Kind = SessionSegmentKind.RecoveryGap,
                    Charged = Money.Zero,
                    Notes = "power_loss_recovery_gap",
                });
            }

            session.Segments.Add(new SessionSegment
            {
                SessionId = session.Id,
                Sequence = nextSeq,
                DeviceId = deviceId,
                PcClass = pcClass,
                PricingProfileId = profileId,
                StartedAt = nowUtc,
                IsBillable = true,
                Kind = SessionSegmentKind.Active,
                Charged = Money.Zero,
            });

            session.Status = SessionStatus.Active;
            session.LastSeenAt = nowUtc;
            recovered = true;

            if (device is not null && device.Status != DeviceStatus.Tamper)
            {
                device.Status = DeviceStatus.InUse;
            }

            auditLogger.Stage(
                "system:recovery",
                "sessions.recovered",
                session.Id.ToString("D"),
                new
                {
                    deviceId,
                    gapStartUtc = gapStart,
                    recoveredAtUtc = nowUtc,
                    unbilledGapSeconds = Math.Max(0, (long)(nowUtc - gapStart).TotalSeconds),
                });

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (device is not null)
            {
                await NotifyDashboardSessionAndDeviceAsync(session, device, nowUtc, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            session.LastSeenAt = nowUtc;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var metrics = await ComputeLiveMetricsAsync(session, nowUtc, cancellationToken).ConfigureAwait(false);
        var info = BuildSessionInfo(session, metrics);

        if (recovered && dispatchSessionStartOnRecover)
        {
            await DispatchCommandAsync(
                deviceId,
                new SessionStart(Guid.CreateVersion7(), nowUtc, info),
                dispatchInBackground: true,
                cancellationToken).ConfigureAwait(false);
        }

        return info;
    }

    private SessionLiveMetrics ComputeMetricsWithContext(
        Session session,
        PricingContext? activeCtx,
        Money? memberBalance,
        string? memberName,
        DateTimeOffset nowUtc)
    {
        var closedBillableTotal = Money.Zero;
        foreach (var seg in session.Segments)
        {
            if (seg.IsBillable && seg.EndedAt.HasValue)
            {
                closedBillableTotal += seg.Charged;
            }
        }

        var openSegment = GetOpenSegment(session);
        var openEstimate = Money.Zero;
        if (openSegment is { IsBillable: true } && activeCtx is not null && nowUtc > openSegment.StartedAt)
        {
            try
            {
                openEstimate = pricingEngine.Estimate(activeCtx, openSegment.StartedAt, nowUtc).Total;
            }
            catch (InvalidOperationException)
            {
                openEstimate = Money.Zero;
            }
        }

        var estimatedTotal = closedBillableTotal + openEstimate;

        if (session.Type == SessionType.PostpaidGuest)
        {
            return new SessionLiveMetrics(null, null, null, estimatedTotal);
        }

        var totalBudget = session.Type == SessionType.Member
            ? (memberBalance ?? Money.Zero)
            : session.PrepaidCredit;

        var budgetForCurrentSegment = totalBudget > closedBillableTotal
            ? totalBudget - closedBillableTotal
            : Money.Zero;

        long? remainingSeconds = null;
        if (activeCtx is not null)
        {
            try
            {
                if (openSegment is { IsBillable: true })
                {
                    var allowedFromSegStart = pricingEngine.RemainingFor(activeCtx, budgetForCurrentSegment, openSegment.StartedAt);
                    if (!allowedFromSegStart.IsUnlimited)
                    {
                        var elapsed = nowUtc > openSegment.StartedAt ? nowUtc - openSegment.StartedAt : TimeSpan.Zero;
                        var remaining = allowedFromSegStart.Duration - elapsed;
                        remainingSeconds = Math.Max(0L, (long)Math.Floor(remaining.TotalSeconds));
                    }
                }
                else
                {
                    var allowedNow = pricingEngine.RemainingFor(activeCtx, budgetForCurrentSegment, nowUtc);
                    if (!allowedNow.IsUnlimited)
                    {
                        remainingSeconds = Math.Max(0L, (long)Math.Floor(allowedNow.Duration.TotalSeconds));
                    }
                }
            }
            catch (InvalidOperationException)
            {
                remainingSeconds = null;
            }
        }

        var remainingBalance = budgetForCurrentSegment > openEstimate
            ? budgetForCurrentSegment - openEstimate
            : Money.Zero;

        return new SessionLiveMetrics(remainingSeconds, remainingBalance, memberName, estimatedTotal);
    }

    private async Task<bool> CloseSegmentAsync(
        Session session,
        SessionSegment segment,
        DateTimeOffset endUtc,
        MemberAuthInfo? memberInfo,
        string actor,
        CancellationToken cancellationToken)
    {
        var clampedEnd = endUtc >= segment.StartedAt ? endUtc : segment.StartedAt;
        segment.EndedAt = clampedEnd;

        if (!segment.IsBillable || clampedEnd <= segment.StartedAt)
        {
            segment.Charged = Money.Zero;
            return false;
        }

        var result = await TryPriceIntervalSafelyAsync(
            session,
            segment.PricingProfileId,
            segment.PcClass,
            segment.StartedAt,
            clampedEnd,
            memberInfo,
            actor,
            cancellationToken).ConfigureAwait(false);

        segment.Charged = result.Charged;
        if (result.HadAnomaly)
        {
            segment.Notes = "pricing_rule_missing_on_close";
        }

        return result.HadAnomaly;
    }

    private async Task<(Money Charged, bool HadAnomaly)> TryPriceIntervalSafelyAsync(
        Session session,
        Guid? pricingProfileId,
        PcClass pcClass,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        MemberAuthInfo? memberInfo,
        string actor,
        CancellationToken cancellationToken)
    {
        var ctx = await pricingLoader
            .TryBuildContextAsync(pricingProfileId, pcClass, memberInfo?.LevelName, memberInfo?.DiscountPercent ?? 0, cancellationToken)
            .ConfigureAwait(false);

        if (ctx is null)
        {
            LogPricingAnomaly(session.Id, pcClass, pricingProfileId);
            auditLogger.Stage(
                actor,
                "sessions.pricing_anomaly_on_close",
                session.Id.ToString("D"),
                new { pcClass = pcClass.ToString(), pricingProfileId, reason = "pricing_profile_missing" });
            return (Money.Zero, true);
        }

        try
        {
            var quote = pricingEngine.Estimate(ctx, startUtc, endUtc);
            return (quote.Total, false);
        }
        catch (InvalidOperationException ex)
        {
            LogPricingAnomaly(session.Id, pcClass, pricingProfileId);
            auditLogger.Stage(
                actor,
                "sessions.pricing_anomaly_on_close",
                session.Id.ToString("D"),
                new { pcClass = pcClass.ToString(), pricingProfileId, reason = ex.Message });
            return (Money.Zero, true);
        }
    }

    private Task DispatchCommandAsync(
        Guid deviceId,
        ServerCommand command,
        bool dispatchInBackground,
        CancellationToken cancellationToken)
    {
        if (!dispatchInBackground)
        {
            return commandDispatcher.SendAsync(deviceId, command, cancellationToken);
        }

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await commandDispatcher.SendAsync(deviceId, command, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogBackgroundCommandDispatchFailed(ex, command.GetType().Name, deviceId);
                }
            },
            CancellationToken.None);

        return Task.CompletedTask;
    }

    private async Task NotifyDashboardSessionAndDeviceAsync(
        Session session,
        Device device,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await dashboardNotifier.NotifySessionChangedAsync(
            new SessionChangedEvent(session.Id, session.DeviceId, session.Status, nowUtc),
            cancellationToken).ConfigureAwait(false);

        await dashboardNotifier.NotifyDeviceStatusChangedAsync(
            new DeviceStatusChangedEvent(device.Id, device.Name, device.Status, device.LastSeenAt, nowUtc),
            cancellationToken).ConfigureAwait(false);
    }

    private static SessionSegment? GetOpenSegment(Session session) =>
        session.Segments
            .Where(s => !s.EndedAt.HasValue)
            .OrderByDescending(s => s.Sequence)
            .FirstOrDefault();

    private static SessionInfo BuildSessionInfo(Session session, SessionLiveMetrics metrics) =>
        new(
            SessionId: session.Id,
            StartedAt: session.StartedAt,
            RemainingSeconds: metrics.RemainingSeconds,
            BalanceRupiah: metrics.BalanceRupiah?.Rupiah,
            MemberName: metrics.MemberName);

    private static SessionDto MapDto(Session session, string deviceName, SessionLiveMetrics metrics) =>
        new(
            Id: session.Id,
            DeviceId: session.DeviceId,
            DeviceName: deviceName,
            MemberId: session.MemberId,
            MemberName: metrics.MemberName,
            Type: session.Type,
            Status: session.Status,
            StartedAtUtc: session.StartedAt,
            EndedAtUtc: session.EndedAt,
            LastSeenAtUtc: session.LastSeenAt,
            PrepaidCredit: session.PrepaidCredit,
            Charged: session.Charged,
            EstimatedTotal: metrics.EstimatedTotal,
            RemainingSeconds: metrics.RemainingSeconds,
            WalletBalance: metrics.BalanceRupiah,
            EndReason: session.EndReason,
            PostpaidStatus: session.PostpaidStatus,
            PricingAnomalyFlagged: session.PricingAnomalyFlagged,
            Version: session.Version,
            Segments: session.Segments
                .OrderBy(s => s.Sequence)
                .Select(s => new SessionSegmentDto(
                    s.Id,
                    s.Sequence,
                    s.DeviceId,
                    s.PcClass,
                    s.PricingProfileId,
                    s.StartedAt,
                    s.EndedAt,
                    s.IsBillable,
                    s.Kind,
                    s.Charged,
                    s.Notes))
                .ToList());

    private static bool IsSessionUniqueConstraintViolation(DbUpdateException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        return message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("ix_sessions_active_device", StringComparison.OrdinalIgnoreCase)
            || message.Contains("ix_sessions_active_member", StringComparison.OrdinalIgnoreCase)
            || message.Contains("23505", StringComparison.OrdinalIgnoreCase)
            || message.Contains("duplicate key value violates unique constraint", StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pricing tariff unavailable while closing session {SessionId} for PcClass={PcClass}, ProfileId={PricingProfileId}. Closing safely with anomaly recorded.")]
    private partial void LogPricingAnomaly(Guid sessionId, PcClass pcClass, Guid? pricingProfileId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background dispatch of {CommandType} for device {DeviceId} failed.")]
    private partial void LogBackgroundCommandDispatchFailed(Exception exception, string commandType, Guid deviceId);
}
