using Shared;

namespace Server.Pricing;

internal readonly record struct RateSegment(DateTimeOffset Start, DateTimeOffset End, Money PerHour, PricingRule? Rule);

internal static class RateSchedule
{
    private const long TicksPerWeek = 7 * TimeSpan.TicksPerDay;

    internal static bool Matches(LocalTimeWindow window, DateTimeOffset instant, TimeZoneInfo zone) =>
        Matches(window, WeekTicks(instant.UtcTicks, zone.GetUtcOffset(instant).Ticks));

    internal static IEnumerable<RateSegment> Enumerate(PricingContext context, DateTimeOffset start, DateTimeOffset end)
    {
        var current = start.UtcTicks;
        var endTicks = end.UtcTicks;
        if (current >= endTicks)
        {
            yield break;
        }

        var periods = BuildWeek(context);
        if (periods.Length == 1)
        {
            yield return CreateSegment(periods[0], current, endTicks);
            yield break;
        }

        var boundaries = periods.Select(period => period.Start).ToArray();
        RateSegment? pending = null;
        foreach (var limit in OffsetChanges(context.TimeZone, current, endTicks).Append(endTicks))
        {
            var offset = context.TimeZone.GetUtcOffset(Utc(current)).Ticks;
            while (current < limit)
            {
                var weekTicks = WeekTicks(current, offset);
                var index = Array.BinarySearch(boundaries, weekTicks);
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

    private static WeeklyPeriod[] BuildWeek(PricingContext context)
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
        foreach (var boundary in boundaries)
        {
            var band = bands.FirstOrDefault(candidate => Matches(candidate.Window, boundary));
            var rule = (PricingRule?)band ?? hourlyRate;
            if (periods.Count == 0 || !ReferenceEquals(periods[^1].Rule, rule))
            {
                var rate = band?.PerHour ?? hourlyRate?.PerHour ?? Money.Zero;
                periods.Add(new WeeklyPeriod(boundary, rate, rule));
            }
        }

        return periods.ToArray();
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

    private readonly record struct WeeklyPeriod(long Start, Money PerHour, PricingRule? Rule);
}
