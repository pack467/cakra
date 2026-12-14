using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Shared;

namespace Server.Pricing;

internal readonly record struct RateSegment(DateTimeOffset Start, DateTimeOffset End, Money PerHour, PricingRule? Rule);

internal readonly record struct WeeklyPeriod(long Start, Money PerHour, PricingRule? Rule);

internal sealed class WeeklySchedule
{
    internal WeeklySchedule(
        ImmutableArray<WeeklyPeriod> periods,
        ImmutableArray<long> boundaries,
        bool hasCompleteCoverage,
        bool allRatesZero,
        long maxPerHourRupiah)
    {
        Periods = periods;
        Boundaries = boundaries;
        HasCompleteCoverage = hasCompleteCoverage;
        AllRatesZero = allRatesZero;
        MaxPerHourRupiah = maxPerHourRupiah;
    }

    internal ImmutableArray<WeeklyPeriod> Periods { get; }

    internal ImmutableArray<long> Boundaries { get; }

    internal bool HasCompleteCoverage { get; }

    internal bool AllRatesZero { get; }

    internal long MaxPerHourRupiah { get; }
}

internal static class RateSchedule
{
    private const long TicksPerWeek = 7 * TimeSpan.TicksPerDay;
    private const int MaxCachedSchedules = 256;
    private static readonly ConcurrentDictionary<ScheduleKey, WeeklySchedule> ScheduleCache =
        new(ScheduleKeyComparer.Instance);

    internal static bool Matches(LocalTimeWindow window, DateTimeOffset instant, TimeZoneInfo zone) =>
        Matches(window, WeekTicks(instant.UtcTicks, zone.GetUtcOffset(instant).Ticks));

    internal static WeeklySchedule GetSchedule(PricingContext context)
    {
        var key = CreateKey(context);
        if (ScheduleCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var schedule = BuildWeek(context);
        if (ScheduleCache.Count >= MaxCachedSchedules)
        {
            ScheduleCache.Clear();
        }

        return ScheduleCache.GetOrAdd(key, schedule);
    }

    internal static IEnumerable<RateSegment> Enumerate(
        WeeklySchedule schedule,
        TimeZoneInfo timeZone,
        DateTimeOffset start,
        DateTimeOffset end)
    {
        var current = start.UtcTicks;
        var endTicks = end.UtcTicks;
        if (current >= endTicks)
        {
            yield break;
        }

        var periods = schedule.Periods;
        if (periods.Length == 1)
        {
            yield return CreateSegment(periods[0], current, endTicks);
            yield break;
        }

        var boundaries = schedule.Boundaries;
        RateSegment? pending = null;
        foreach (var limit in OffsetChanges(timeZone, current, endTicks).Append(endTicks))
        {
            var offset = timeZone.GetUtcOffset(Utc(current)).Ticks;
            while (current < limit)
            {
                var weekTicks = WeekTicks(current, offset);
                var index = boundaries.BinarySearch(weekTicks);
                var next = index >= 0 ? index + 1 : ~index;
                var boundary = next < boundaries.Length ? boundaries[next] : TicksPerWeek;
                var segmentEnd = Math.Min(limit, current + boundary - weekTicks);
                var period = periods[next - 1];

                if (pending is { } previous && ReferenceEquals(previous.Rule, period.Rule))
                {
                    pending = previous with { End = Utc(segmentEnd) };
                }
                else
                {
                    if (pending is { } complete)
                    {
                        yield return complete;
                    }

                    pending = CreateSegment(period, current, segmentEnd);
                }

                current = segmentEnd;
            }
        }

        if (pending is { } last)
        {
            yield return last;
        }
    }

    private static WeeklySchedule BuildWeek(PricingContext context)
    {
        var rates = context.Rules
            .Where(rule => rule switch
            {
                HourlyRate rate => rate.PcClass == context.PcClass,
                TimeBand band => band.PcClass == context.PcClass && band.Window.Days.Count > 0,
                _ => false,
            })
            .OrderByDescending(rule => rule.Priority)
            .ThenBy(rule => rule.Id)
            .ToArray();

        var hourlyRate = rates.OfType<HourlyRate>().FirstOrDefault();
        var bands = rates.TakeWhile(rule => rule is TimeBand).Cast<TimeBand>().ToArray();
        var boundaries = bands.SelectMany(band => WindowBoundaries(band.Window)).Append(0).Distinct().Order();
        var periods = new List<WeeklyPeriod>();
        var hasCompleteCoverage = true;
        var allRatesZero = true;
        var maxPerHour = 0L;

        foreach (var boundary in boundaries)
        {
            var band = bands.FirstOrDefault(candidate => Matches(candidate.Window, boundary));
            var rule = (PricingRule?)band ?? hourlyRate;
            if (periods.Count == 0 || !ReferenceEquals(periods[^1].Rule, rule))
            {
                var rate = band?.PerHour ?? hourlyRate?.PerHour ?? Money.Zero;
                periods.Add(new WeeklyPeriod(boundary, rate, rule));
                if (rule is null)
                {
                    hasCompleteCoverage = false;
                }
                else if (rate.Rupiah > 0)
                {
                    allRatesZero = false;
                    if (rate.Rupiah > maxPerHour)
                    {
                        maxPerHour = rate.Rupiah;
                    }
                }
            }
        }

        var immutablePeriods = periods.ToImmutableArray();
        var immutableBoundaries = periods.Select(period => period.Start).ToImmutableArray();
        return new WeeklySchedule(
            immutablePeriods,
            immutableBoundaries,
            hasCompleteCoverage,
            hasCompleteCoverage && allRatesZero,
            maxPerHour);
    }

    private static ScheduleKey CreateKey(PricingContext context)
    {
        var stamps = new List<RateRuleStamp>();
        var hash = new HashCode();
        hash.Add(context.PcClass);

        foreach (var rule in context.Rules)
        {
            switch (rule)
            {
                case HourlyRate rate when rate.PcClass == context.PcClass:
                    stamps.Add(new RateRuleStamp(rate, 0));
                    hash.Add(RuntimeHelpers.GetHashCode(rate));
                    break;
                case TimeBand band when band.PcClass == context.PcClass:
                    var mask = ComputeDayMask(band.Window.Days);
                    stamps.Add(new RateRuleStamp(band, mask));
                    hash.Add(RuntimeHelpers.GetHashCode(band));
                    hash.Add(mask);
                    break;
            }
        }

        return new ScheduleKey(context.PcClass, stamps.ToArray(), hash.ToHashCode());
    }

    private static byte ComputeDayMask(IReadOnlyCollection<DayOfWeek> days)
    {
        byte mask = 0;
        foreach (var day in days)
        {
            mask |= (byte)(1 << (int)day);
        }

        return mask;
    }

    private static IEnumerable<long> WindowBoundaries(LocalTimeWindow window)
    {
        foreach (var day in window.Days)
        {
            var startDay = (int)day;
            var endDay = window.StartsAt < window.EndsAt ? startDay : (startDay + 1) % 7;
            yield return startDay * TimeSpan.TicksPerDay + window.StartsAt.Ticks;
            yield return endDay * TimeSpan.TicksPerDay + window.EndsAt.Ticks;
        }
    }

    private static bool Matches(LocalTimeWindow window, long weekTicks)
    {
        var day = (DayOfWeek)(weekTicks / TimeSpan.TicksPerDay);
        var time = new TimeOnly(weekTicks % TimeSpan.TicksPerDay);
        if (window.StartsAt < window.EndsAt)
        {
            return time >= window.StartsAt && time < window.EndsAt && window.Days.Contains(day);
        }

        // The part of an overnight window before its end belongs to the previous day.
        var previous = (DayOfWeek)(((int)day + 6) % 7);
        return time >= window.StartsAt ? window.Days.Contains(day) : time < window.EndsAt && window.Days.Contains(previous);
    }

    private static SortedSet<long> OffsetChanges(TimeZoneInfo zone, long start, long end)
    {
        var rules = zone.GetAdjustmentRules();
        var offsets = new HashSet<long> { zone.BaseUtcOffset.Ticks };
        foreach (var rule in rules)
        {
            var standard = zone.BaseUtcOffset.Ticks + rule.BaseUtcOffsetDelta.Ticks;
            offsets.Add(standard);
            offsets.Add(standard + rule.DaylightDelta.Ticks);
        }

        var changes = new SortedSet<long>();
        if (offsets.Count == 1)
        {
            return changes;
        }

        var firstYear = Utc(start).Year - 1;
        var lastYear = Utc(end).Year + 1;
        foreach (var rule in rules)
        {
            var from = Math.Max(firstYear, rule.DateStart.Year);
            var to = Math.Min(lastYear, rule.DateEnd.Year);
            if (from > to)
            {
                continue;
            }

            AddChange(rule.DateStart.Date.Ticks);
            AddChange(rule.DateEnd.Date.Ticks + TimeSpan.TicksPerDay);
            for (var year = from; year <= to; year++)
            {
                AddTransition(year, rule.DaylightTransitionStart);
                AddTransition(year, rule.DaylightTransitionEnd);
            }
        }

        return changes;

        void AddTransition(int year, TimeZoneInfo.TransitionTime transition)
        {
            if (transition.Month == 0)
            {
                return;
            }

            var localTime = TransitionTicks(year, transition);
            AddChange(localTime);
            // On Unix a rule can expose the last millisecond before the actual transition.
            AddChange(localTime + TimeSpan.TicksPerMillisecond);
        }

        void AddChange(long localTicks)
        {
            foreach (var offset in offsets)
            {
                var instant = localTicks - offset;
                if (instant > start && instant < end && !changes.Contains(instant) &&
                    zone.GetUtcOffset(Utc(instant - 1)) != zone.GetUtcOffset(Utc(instant)))
                {
                    changes.Add(instant);
                }
            }
        }
    }

    private static long TransitionTicks(int year, TimeZoneInfo.TransitionTime transition)
    {
        var daysInMonth = DateTime.DaysInMonth(year, transition.Month);
        var day = Math.Min(transition.Day, daysInMonth);
        if (!transition.IsFixedDateRule)
        {
            var first = new DateTime(year, transition.Month, 1);
            var difference = ((int)transition.DayOfWeek - (int)first.DayOfWeek + 7) % 7;
            day = 1 + difference + (transition.Week - 1) * 7;
            if (day > daysInMonth)
            {
                day -= 7;
            }
        }

        return new DateTime(year, transition.Month, day).Ticks + transition.TimeOfDay.Ticks;
    }

    private static RateSegment CreateSegment(WeeklyPeriod period, long start, long end) =>
        new(Utc(start), Utc(end), period.PerHour, period.Rule);

    // DateTime's epoch is Monday, while DayOfWeek starts on Sunday.
    private static long WeekTicks(long utcTicks, long offset) =>
        (utcTicks + offset + TimeSpan.TicksPerDay) % TicksPerWeek;

    private static DateTimeOffset Utc(long ticks) => new(ticks, TimeSpan.Zero);

    private readonly record struct RateRuleStamp(PricingRule Rule, byte DayMask);

    private readonly struct ScheduleKey(PcClass pcClass, RateRuleStamp[] stamps, int hash)
    {
        internal PcClass PcClass { get; } = pcClass;

        internal RateRuleStamp[] Stamps { get; } = stamps;

        internal int Hash { get; } = hash;
    }

    private sealed class ScheduleKeyComparer : IEqualityComparer<ScheduleKey>
    {
        internal static readonly ScheduleKeyComparer Instance = new();

        public bool Equals(ScheduleKey x, ScheduleKey y)
        {
            if (x.PcClass != y.PcClass || x.Stamps.Length != y.Stamps.Length)
            {
                return false;
            }

            for (var i = 0; i < x.Stamps.Length; i++)
            {
                if (!ReferenceEquals(x.Stamps[i].Rule, y.Stamps[i].Rule) || x.Stamps[i].DayMask != y.Stamps[i].DayMask)
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(ScheduleKey obj) => obj.Hash;
    }
}
