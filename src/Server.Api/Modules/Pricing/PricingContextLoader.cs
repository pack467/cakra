using Microsoft.EntityFrameworkCore;
using Server.Data;
using Server.Pricing;
using Shared;

namespace Server.Api.Modules.Pricing;

public sealed record DevicePricingInfo(
    Guid DeviceId,
    string DeviceName,
    Guid? GroupId,
    PcClass PcClass,
    Guid? PricingProfileId,
    PricingContext? Context);

public interface IPricingContextLoader
{
    Task<DevicePricingInfo?> LoadForDeviceAsync(
        Guid deviceId,
        string? memberLevelName = null,
        int memberLevelDiscountPercent = 0,
        CancellationToken cancellationToken = default);

    Task<PricingContext?> TryBuildContextAsync(
        Guid? pricingProfileId,
        PcClass pcClass,
        string? memberLevelName = null,
        int memberLevelDiscountPercent = 0,
        CancellationToken cancellationToken = default);

    void EnsureTariffAvailable(PricingContext? context, PcClass pcClass, Guid? pricingProfileId, DateTimeOffset atUtc);

    Money EstimateMinimumUnitCost(PricingContext context, DateTimeOffset atUtc);

    int ResolveBillingUnitMinutes(PricingContext context);
}

public sealed class PricingContextLoader : IPricingContextLoader
{
    private readonly BillingDbContext db;
    private readonly IPricingEngine pricingEngine;

    public PricingContextLoader(BillingDbContext db, IPricingEngine pricingEngine)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(pricingEngine);
        this.db = db;
        this.pricingEngine = pricingEngine;
    }

    public async Task<DevicePricingInfo?> LoadForDeviceAsync(
        Guid deviceId,
        string? memberLevelName = null,
        int memberLevelDiscountPercent = 0,
        CancellationToken cancellationToken = default)
    {
        var device = await db.Devices
            .AsNoTracking()
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
            .ConfigureAwait(false);

        if (device is null)
        {
            return null;
        }

        var pcClass = device.Group?.PcClass ?? PcClass.Regular;
        var profileId = device.Group?.PricingProfileId;
        var context = await TryBuildContextAsync(profileId, pcClass, memberLevelName, memberLevelDiscountPercent, cancellationToken)
            .ConfigureAwait(false);

        return new DevicePricingInfo(
            device.Id,
            device.Name,
            device.GroupId,
            pcClass,
            profileId,
            context);
    }

    public async Task<PricingContext?> TryBuildContextAsync(
        Guid? pricingProfileId,
        PcClass pcClass,
        string? memberLevelName = null,
        int memberLevelDiscountPercent = 0,
        CancellationToken cancellationToken = default)
    {
        if (!pricingProfileId.HasValue)
        {
            return null;
        }

        var profile = await db.PricingProfiles
            .AsNoTracking()
            .Include(p => p.Rules)
            .SingleOrDefaultAsync(p => p.Id == pricingProfileId.Value, cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            return null;
        }

        var rules = new List<PricingRule>(profile.Rules.Count + 1);
        foreach (var entry in profile.Rules)
        {
            var mapped = PricingRuleMapper.TryMap(entry);
            if (mapped is not null)
            {
                rules.Add(mapped);
            }
        }

        if (!string.IsNullOrWhiteSpace(memberLevelName)
            && memberLevelDiscountPercent > 0
            && !rules.OfType<MemberDiscount>().Any(d => string.Equals(d.Level, memberLevelName, StringComparison.OrdinalIgnoreCase)))
        {
            rules.Add(new MemberDiscount(long.MaxValue, 0, memberLevelName, memberLevelDiscountPercent));
        }

        return new PricingContext(pcClass, rules)
        {
            MemberLevel = string.IsNullOrWhiteSpace(memberLevelName) ? null : memberLevelName,
        };
    }

    public void EnsureTariffAvailable(PricingContext? context, PcClass pcClass, Guid? pricingProfileId, DateTimeOffset atUtc)
    {
        if (context is null)
        {
            throw new PricingTariffUnavailableException(
                $"No pricing profile is assigned for PC class '{pcClass}'.",
                pcClass,
                pricingProfileId);
        }

        try
        {
            _ = pricingEngine.Estimate(context, atUtc, atUtc.AddMinutes(1));
        }
        catch (InvalidOperationException ex)
        {
            throw new PricingTariffUnavailableException(
                $"No hourly tariff is configured for PC class '{pcClass}' in the assigned pricing profile.",
                pcClass,
                pricingProfileId,
                ex);
        }
    }

    public Money EstimateMinimumUnitCost(PricingContext context, DateTimeOffset atUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        var unitMinutes = ResolveBillingUnitMinutes(context);
        var quote = pricingEngine.Estimate(context, atUtc, atUtc.AddMinutes(unitMinutes));
        return quote.Total;
    }

    public int ResolveBillingUnitMinutes(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var unit = context.Rules
            .OfType<BillingUnit>()
            .OrderByDescending(u => u.Priority)
            .ThenBy(u => u.Id)
            .FirstOrDefault();

        return unit is { Minutes: > 0 } ? unit.Minutes : 1;
    }
}
