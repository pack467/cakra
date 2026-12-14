using Server.Pricing;
using Shared;

namespace Billing.Tests.Pricing;

public class RateScheduleTests
{
    private static readonly PricingEngine Engine = new();

    [Fact]
    public void AForwardClockChangeCanEnterABandWhoseStartWasSkipped()
    {
        var start = new DateTimeOffset(2026, 1, 19, 20, 0, 0, TimeSpan.Zero);
        var context = WithBase(CreateHalfHourDaylightZone(),
            Band(2, 1, [DayOfWeek.Tuesday], new TimeOnly(2, 15), new TimeOnly(3, 0)));

        var quote = Engine.Estimate(context, start, start.AddMinutes(30));

        Assert.Equal(4_500, quote.Total.Rupiah);
        Assert.Collection(quote.Lines,
            line => AssertLine(line, start, 15, 6_000),
            line => AssertLine(line, start.AddMinutes(15), 15, 12_000));
    }

    [Fact]
    public void ABackwardClockChangeLeavesAndReentersTheSameBand()
    {
        var start = new DateTimeOffset(2026, 7, 19, 19, 0, 0, TimeSpan.Zero);
        var context = WithBase(CreateHalfHourDaylightZone(),
            Band(2, 1, [DayOfWeek.Monday], new TimeOnly(1, 45), new TimeOnly(2, 30)));

        var quote = Engine.Estimate(context, start, start.AddMinutes(75));

        Assert.Equal(10_500, quote.Total.Rupiah);
        Assert.Collection(quote.Lines,
            line => AssertLine(line, start, 30, 6_000),
            line => AssertLine(line, start.AddMinutes(30), 15, 12_000),
            line => AssertLine(line, start.AddMinutes(45), 15, 6_000),
            line => AssertLine(line, start.AddMinutes(60), 15, 12_000));
    }

    [Fact]
    public void AnOvernightBandIsContinuousAcrossTheWeeklyBoundary()
    {
        var start = new DateTimeOffset(2026, 12, 12, 22, 0, 0, TimeSpan.Zero);
        var band = Band(2, 1, [DayOfWeek.Saturday], new TimeOnly(22, 0), new TimeOnly(6, 0));
        var emptyBand = Band(3, 2, [], new TimeOnly(22, 0), new TimeOnly(6, 0));
        var weakerBand = Band(4, -1, [DayOfWeek.Sunday], new TimeOnly(0, 0), new TimeOnly(0, 0));

        var quote = Engine.Estimate(WithBase(TimeZoneInfo.Utc, band, emptyBand, weakerBand), start, start.AddHours(8));

        Assert.Equal(96_000, quote.Total.Rupiah);
        var line = Assert.Single(quote.Lines);
        Assert.Same(band, line.Rule);
        AssertLine(line, start, 480, 12_000);
    }

    [Fact]
    public void ATimeBandAloneCoversOnlyTheConfiguredHours()
    {
        var start = new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);
        var band = Band(2, 1, [DayOfWeek.Sunday], new TimeOnly(8, 0), new TimeOnly(10, 0));
        var context = new PricingContext(PcClass.Regular, [band]) { TimeZone = TimeZoneInfo.Utc };

        Assert.Equal(24_000, Engine.Estimate(context, start, start.AddHours(2)).Total.Rupiah);
        Assert.Throws<InvalidOperationException>(() => Engine.Estimate(context, start, start.AddHours(3)));
    }

    [Theory]
    [InlineData(-14, DayOfWeek.Sunday, 9, 11)]
    [InlineData(14, DayOfWeek.Saturday, 12, 14)]
    public void ClockCalculationKeepsUtcQuoteBoundsAtDateTimeLimits(int offset, DayOfWeek day, int from, int to)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Extreme offset", TimeSpan.FromHours(offset),
            "Extreme offset", "Extreme offset");
        var band = Band(2, 1, [day], new TimeOnly(from, 0), new TimeOnly(to, 0));
        var start = offset < 0 ? DateTimeOffset.MinValue : DateTimeOffset.MaxValue.AddHours(-1);

        var quote = Engine.Estimate(WithBase(zone, band), start, start.AddHours(1));

        Assert.Equal(12_000, quote.Total.Rupiah);
        AssertLine(Assert.Single(quote.Lines), start, 60, 12_000);
    }

    [Fact]
    public void DefaultTimeZoneTriesIanaThenWindowsThenFixedUtcPlusSeven()
    {
        var ianaZone = TimeZoneInfo.CreateCustomTimeZone("Asia/Jakarta", TimeSpan.FromHours(7), "WIB", "WIB");
        var windowsZone = TimeZoneInfo.CreateCustomTimeZone("SE Asia Standard Time", TimeSpan.FromHours(7), "WIB", "WIB");

        var queriedForIana = new List<string>();
        var first = PricingContext.ResolveDefaultTimeZone(id =>
        {
            queriedForIana.Add(id);
            return id == "Asia/Jakarta" ? ianaZone : throw new TimeZoneNotFoundException(id);
        });
        Assert.Same(ianaZone, first);
        Assert.Equal(["Asia/Jakarta"], queriedForIana);

        var queriedForWindows = new List<string>();
        var second = PricingContext.ResolveDefaultTimeZone(id =>
        {
            queriedForWindows.Add(id);
            return id == "SE Asia Standard Time" ? windowsZone : throw new TimeZoneNotFoundException(id);
        });
        Assert.Same(windowsZone, second);
        Assert.Equal(["Asia/Jakarta", "SE Asia Standard Time"], queriedForWindows);

        var queriedForFallback = new List<string>();
        var fallback = PricingContext.ResolveDefaultTimeZone(id =>
        {
            queriedForFallback.Add(id);
            throw id == "Asia/Jakarta"
                ? new TimeZoneNotFoundException(id)
                : new InvalidTimeZoneException(id);
        });
        Assert.Equal(["Asia/Jakarta", "SE Asia Standard Time"], queriedForFallback);
        Assert.Equal(TimeSpan.FromHours(7), fallback.BaseUtcOffset);
        Assert.False(fallback.SupportsDaylightSavingTime);

        // Fallback UTC+7 zone prices local WIB night band accurately (15:00 UTC = 22:00 WIB).
        var nightBand = Band(2, 1, [DayOfWeek.Monday], new TimeOnly(22, 0), new TimeOnly(6, 0));
        var startUtc = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);
        var quote = Engine.Estimate(WithBase(fallback, nightBand), startUtc, startUtc.AddHours(1));
        Assert.Equal(12_000L, quote.Total.Rupiah);
    }

    private static PricingContext WithBase(TimeZoneInfo zone, params TimeBand[] bands) =>
        new(PcClass.Regular, [new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(6_000)), .. bands])
        {
            TimeZone = zone,
        };

    private static TimeBand Band(long id, int priority, IReadOnlyCollection<DayOfWeek> days, TimeOnly start, TimeOnly end) =>
        new(id, priority, "Special rate", new LocalTimeWindow(days, start, end), PcClass.Regular, Money.FromRupiah(12_000));

    private static TimeZoneInfo CreateHalfHourDaylightZone()
    {
        var localTime = new DateTime(1, 1, 1, 2, 0, 0);
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(localTime, 1, 20);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(localTime, 7, 20);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31),
            TimeSpan.FromMinutes(30), start, end);

        return TimeZoneInfo.CreateCustomTimeZone("Quarter-hour zone", TimeSpan.FromMinutes(345),
            "Quarter-hour zone", "Quarter-hour standard", "Quarter-hour daylight", [rule]);
    }

    private static void AssertLine(QuoteLine line, DateTimeOffset start, int minutes, long perHour)
    {
        Assert.Equal(start, line.Start);
        Assert.Equal(start.AddMinutes(minutes), line.End);
        Assert.Equal(TimeSpan.Zero, line.Start?.Offset);
        Assert.Equal(TimeSpan.Zero, line.End?.Offset);
        Assert.Equal(Money.FromRupiah(perHour), line.PerHour);
    }
}
