using System.Globalization;
using System.Text.Json;
using Server.Core.Pricing;
using Server.Pricing;
using Shared;

namespace Server.Api.Modules.Pricing;

public static class PricingRuleMapper
{
    public static PricingRule? TryMap(PricingRuleEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(entry.Kind) || string.IsNullOrWhiteSpace(entry.ParamsJson))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(entry.ParamsJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"Pricing rule {entry.Id} ({entry.Kind}) params_json must be a JSON object.");
        }

        return entry.Kind.Trim() switch
        {
            nameof(HourlyRate) => MapHourlyRate(entry, root),
            nameof(TimeBand) => MapTimeBand(entry, root),
            nameof(BillingUnit) => MapBillingUnit(entry, root),
            nameof(MinimumCharge) => MapMinimumCharge(entry, root),
            nameof(Package) => MapPackage(entry, root, isNightPackage: false),
            nameof(NightPackage) => MapPackage(entry, root, isNightPackage: true),
            nameof(MemberDiscount) => MapMemberDiscount(entry, root),
            nameof(CouponRule) => MapCouponRule(entry, root),
            nameof(TopUpBonus) => MapTopUpBonus(entry, root),
            _ => null,
        };
    }

    private static HourlyRate MapHourlyRate(PricingRuleEntry entry, JsonElement root)
    {
        var pcClass = ReadPcClass(root, "pcClass");
        var perHour = ReadRupiah(root, "perHourRupiah", "perHour");
        return new HourlyRate(entry.Id, entry.Priority, pcClass, Money.FromRupiah(perHour));
    }

    private static TimeBand MapTimeBand(PricingRuleEntry entry, JsonElement root)
    {
        var name = ReadRequiredString(root, "name");
        var pcClass = ReadPcClass(root, "pcClass");
        var perHour = ReadRupiah(root, "perHourRupiah", "perHour");
        var window = ReadLocalTimeWindow(root);
        return new TimeBand(entry.Id, entry.Priority, name, window, pcClass, Money.FromRupiah(perHour));
    }

    private static BillingUnit MapBillingUnit(PricingRuleEntry entry, JsonElement root)
    {
        var minutes = ReadRequiredInt(root, "minutes");
        var mode = RoundingMode.Up;
        if (TryGetProperty(root, "mode", out var modeProp))
        {
            mode = ParseEnum<RoundingMode>(modeProp, "mode");
        }

        return new BillingUnit(entry.Id, entry.Priority, minutes, mode);
    }

    private static MinimumCharge MapMinimumCharge(PricingRuleEntry entry, JsonElement root)
    {
        var amount = ReadRupiah(root, "amountRupiah", "amount");
        return new MinimumCharge(entry.Id, entry.Priority, Money.FromRupiah(amount));
    }

    private static Package MapPackage(PricingRuleEntry entry, JsonElement root, bool isNightPackage)
    {
        var name = ReadRequiredString(root, "name");
        var durationMinutes = ReadRequiredInt(root, "durationMinutes");
        var price = ReadRupiah(root, "priceRupiah", "price");
        LocalTimeWindow? validHours = null;
        if (TryGetProperty(root, "startsAt", out _) && TryGetProperty(root, "endsAt", out _))
        {
            validHours = ReadLocalTimeWindow(root);
        }

        DateTimeOffset? expiresAt = null;
        if (TryGetProperty(root, "expiresAt", out var expProp) && expProp.ValueKind == JsonValueKind.String)
        {
            expiresAt = DateTimeOffset.Parse(expProp.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        }

        if (isNightPackage)
        {
            if (validHours is null)
            {
                throw new InvalidOperationException($"NightPackage rule {entry.Id} requires startsAt/endsAt/days.");
            }

            return new NightPackage(entry.Id, entry.Priority, name, TimeSpan.FromMinutes(durationMinutes), Money.FromRupiah(price), validHours, expiresAt);
        }

        return new Package(entry.Id, entry.Priority, name, TimeSpan.FromMinutes(durationMinutes), Money.FromRupiah(price), validHours, expiresAt);
    }

    private static MemberDiscount MapMemberDiscount(PricingRuleEntry entry, JsonElement root)
    {
        var level = ReadRequiredString(root, "level");
        var percent = ReadRequiredInt(root, "percent");
        return new MemberDiscount(entry.Id, entry.Priority, level, percent);
    }

    private static CouponRule MapCouponRule(PricingRuleEntry entry, JsonElement root)
    {
        var code = ReadRequiredString(root, "code");
        int? percent = TryGetProperty(root, "percent", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;
        Money? fixedDiscount = TryGetProperty(root, "fixedDiscountRupiah", out var f) && f.ValueKind == JsonValueKind.Number
            ? Money.FromRupiah(f.GetInt64())
            : null;
        int? quota = TryGetProperty(root, "quota", out var q) && q.ValueKind == JsonValueKind.Number ? q.GetInt32() : null;
        DateTimeOffset? validFrom = TryGetProperty(root, "validFrom", out var vf) && vf.ValueKind == JsonValueKind.String
            ? DateTimeOffset.Parse(vf.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;
        DateTimeOffset? expiresAt = TryGetProperty(root, "expiresAt", out var ex) && ex.ValueKind == JsonValueKind.String
            ? DateTimeOffset.Parse(ex.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;
        return new CouponRule(entry.Id, entry.Priority, code, percent, fixedDiscount, quota, validFrom, expiresAt);
    }

    private static TopUpBonus MapTopUpBonus(PricingRuleEntry entry, JsonElement root)
    {
        var minimum = ReadRupiah(root, "minimumRupiah", "minimum");
        var bonus = ReadRupiah(root, "bonusRupiah", "bonus");
        return new TopUpBonus(entry.Id, entry.Priority, Money.FromRupiah(minimum), Money.FromRupiah(bonus));
    }

    private static LocalTimeWindow ReadLocalTimeWindow(JsonElement root)
    {
        var startsAt = TimeOnly.Parse(ReadRequiredString(root, "startsAt"), CultureInfo.InvariantCulture);
        var endsAt = TimeOnly.Parse(ReadRequiredString(root, "endsAt"), CultureInfo.InvariantCulture);
        var days = new List<DayOfWeek>();
        if (TryGetProperty(root, "days", out var daysProp) && daysProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in daysProp.EnumerateArray())
            {
                days.Add(ParseEnum<DayOfWeek>(item, "days"));
            }
        }
        else
        {
            days.AddRange(Enum.GetValues<DayOfWeek>());
        }

        return new LocalTimeWindow(days, startsAt, endsAt);
    }

    private static PcClass ReadPcClass(JsonElement root, string name)
    {
        if (!TryGetProperty(root, name, out var prop))
        {
            throw new InvalidOperationException($"Missing required pricing rule property '{name}'.");
        }

        return ParseEnum<PcClass>(prop, name);
    }

    private static long ReadRupiah(JsonElement root, string primary, string fallback)
    {
        if (TryGetProperty(root, primary, out var prop) && prop.TryGetInt64(out var val))
        {
            return val;
        }

        if (TryGetProperty(root, fallback, out var fb) && fb.TryGetInt64(out var fbVal))
        {
            return fbVal;
        }

        throw new InvalidOperationException($"Missing integer rupiah property '{primary}'.");
    }

    private static int ReadRequiredInt(JsonElement root, string name)
    {
        if (!TryGetProperty(root, name, out var prop) || !prop.TryGetInt32(out var val))
        {
            throw new InvalidOperationException($"Missing required integer property '{name}'.");
        }

        return val;
    }

    private static string ReadRequiredString(JsonElement root, string name)
    {
        if (!TryGetProperty(root, name, out var prop) || prop.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(prop.GetString()))
        {
            throw new InvalidOperationException($"Missing required string property '{name}'.");
        }

        return prop.GetString()!.Trim();
    }

    private static TEnum ParseEnum<TEnum>(JsonElement prop, string name)
        where TEnum : struct, Enum
    {
        if (prop.ValueKind == JsonValueKind.String && Enum.TryParse<TEnum>(prop.GetString(), ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var numeric) && Enum.IsDefined(typeof(TEnum), numeric))
        {
            return (TEnum)(object)numeric;
        }

        throw new InvalidOperationException($"Invalid enum value for property '{name}'.");
    }

    private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
