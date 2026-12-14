using System.Globalization;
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
}
