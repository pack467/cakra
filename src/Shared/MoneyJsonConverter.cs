using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shared;

public sealed class MoneyJsonConverter : JsonConverter<Money>
{
    public override Money Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out var rupiah))
        {
            throw new JsonException("Money must be a 64-bit integer rupiah number.");
        }

        return Money.FromRupiah(rupiah);
    }

    public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Rupiah);
    }
}
