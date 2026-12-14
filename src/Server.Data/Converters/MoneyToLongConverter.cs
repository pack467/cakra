using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Shared;

namespace Server.Data.Converters;

public sealed class MoneyToLongConverter : ValueConverter<Money, long>
{
    public MoneyToLongConverter()
        : base(
            money => money.Rupiah,
            rupiah => Money.FromRupiah(rupiah))
    {
    }
}
