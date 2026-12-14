using System.Globalization;
using System.Text.Json.Serialization;

namespace Shared;

[JsonConverter(typeof(MoneyJsonConverter))]
public readonly record struct Money : IComparable<Money>
{
    private static readonly CultureInfo RupiahCulture = CultureInfo.GetCultureInfo("id-ID");

    private Money(long rupiah) => Rupiah = rupiah;

    public long Rupiah { get; }

    public static Money Zero => default;

    public static Money FromRupiah(long rupiah) => new(rupiah);

    public int CompareTo(Money other) => Rupiah.CompareTo(other.Rupiah);

    public static Money operator +(Money left, Money right) => new(checked(left.Rupiah + right.Rupiah));

    public static Money operator -(Money left, Money right) => new(checked(left.Rupiah - right.Rupiah));

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"Rp {Rupiah.ToString("N0", RupiahCulture)}";
}
