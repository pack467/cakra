using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Server.Data.Converters;

public sealed class UtcDateTimeOffsetToStringConverter : ValueConverter<DateTimeOffset, string>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public UtcDateTimeOffsetToStringConverter()
        : base(
            value => value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture),
            value => DateTimeOffset.ParseExact(
                value,
                Format,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal))
    {
    }
}
