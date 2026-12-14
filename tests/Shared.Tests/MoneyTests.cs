using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using Shared;

namespace Billing.Tests.SharedProject;

public class MoneyTests
{
    [Fact]
    public void ZeroIsTheDefaultValue()
    {
        Money.Zero.Should().Be(default(Money));
        Money.Zero.Should().Be(Money.FromRupiah(0));
        Money.Zero.Rupiah.Should().Be(0);
    }

    [Fact]
    public void ArithmeticUsesExactSignedRupiah()
    {
        var topUp = Money.FromRupiah(12_500);
        var charge = Money.FromRupiah(-5_001);

        (topUp + charge).Rupiah.Should().Be(7_499);
        (charge - topUp).Rupiah.Should().Be(-17_501);
        (Money.FromRupiah(long.MaxValue) + charge).Rupiah.Should().Be(long.MaxValue - 5_001);
    }

    [Fact]
    public void OrdersAndComparesByRupiah()
    {
        var small = Money.FromRupiah(-12_500);
        var large = Money.FromRupiah(8_000);
        var sameValue = Money.FromRupiah(8_000);

        (small < large).Should().BeTrue();
        (large > small).Should().BeTrue();
        (small <= large).Should().BeTrue();
        (large >= small).Should().BeTrue();
        (large <= sameValue).Should().BeTrue();
        (large >= sameValue).Should().BeTrue();
        (large == sameValue).Should().BeTrue();
        (large != small).Should().BeTrue();
        small.CompareTo(large).Should().BeNegative();
        large.CompareTo(sameValue).Should().Be(0);
        large.CompareTo(small).Should().BePositive();
    }

    [Theory]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(long.MinValue, -1L)]
    public void AdditionThrowsOnOverflowInUncheckedCode(long left, long right)
    {
        var first = Money.FromRupiah(left);
        var second = Money.FromRupiah(right);

        Assert.Throws<OverflowException>(() => unchecked(first + second));
    }

    [Theory]
    [InlineData(long.MaxValue, -1L)]
    [InlineData(long.MinValue, 1L)]
    public void SubtractionThrowsOnOverflowInUncheckedCode(long left, long right)
    {
        var first = Money.FromRupiah(left);
        var second = Money.FromRupiah(right);

        Assert.Throws<OverflowException>(() => unchecked(first - second));
    }

    [Theory]
    [InlineData(0L, "Rp 0")]
    [InlineData(12_500L, "Rp 12.500")]
    [InlineData(-12_500L, "Rp -12.500")]
    [InlineData(long.MaxValue, "Rp 9.223.372.036.854.775.807")]
    [InlineData(long.MinValue, "Rp -9.223.372.036.854.775.808")]
    public void FormatsRupiahInIndonesianRegardlessOfCurrentCulture(long rupiah, string expected)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

            Money.FromRupiah(rupiah).ToString().Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData(0L, "0")]
    [InlineData(12_500L, "12500")]
    [InlineData(-5_001L, "-5001")]
    [InlineData(long.MaxValue, "9223372036854775807")]
    [InlineData(long.MinValue, "-9223372036854775808")]
    public void JsonRoundTripsAsIntegerRupiahAcrossDefaultAndWebOptions(long rupiah, string expectedJson)
    {
        var value = Money.FromRupiah(rupiah);

        var defaultJson = JsonSerializer.Serialize(value);
        defaultJson.Should().Be(expectedJson);
        JsonSerializer.Deserialize<Money>(defaultJson).Should().Be(value);

        var webJson = JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
        webJson.Should().Be(expectedJson);
        JsonSerializer.Deserialize<Money>(webJson, JsonSerializerOptions.Web).Should().Be(value);
    }

    [Fact]
    public void NullableMoneyRoundTripsNullAndIntegerInJson()
    {
        JsonSerializer.Serialize<Money?>(null, JsonSerializerOptions.Web).Should().Be("null");
        JsonSerializer.Deserialize<Money?>("null", JsonSerializerOptions.Web).Should().BeNull();
        JsonSerializer.Deserialize<Money?>("12500", JsonSerializerOptions.Web).Should().Be(Money.FromRupiah(12_500));
    }

    [Theory]
    [InlineData("""{"rupiah":12500}""")]
    [InlineData("""{"Rupiah":12500}""")]
    [InlineData("\"12500\"")]
    [InlineData("\"Rp 12.500\"")]
    [InlineData("12.5")]
    [InlineData("12.0")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("[12500]")]
    [InlineData("9223372036854775808")]
    public void JsonDeserializationRejectsNonIntegerPayloads(string invalidJson)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Money>(invalidJson));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Money>(invalidJson, JsonSerializerOptions.Web));
    }
}
