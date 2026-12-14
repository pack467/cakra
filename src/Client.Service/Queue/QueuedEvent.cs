using System.Text.Json;
using System.Text.Json.Serialization;

namespace Client.Service.Queue;

[JsonConverter(typeof(JsonStringEnumConverter<QueuedEventKind>))]
public enum QueuedEventKind
{
    CommandAck = 0,
    TamperEvent = 1,
    LogoutRequest = 2,
    ChatMessage = 3,
    PrintEvent = 4,
}

public sealed record QueuedEvent(
    Guid Id,
    QueuedEventKind Kind,
    string PayloadJson,
    long EnqueuedAtMonotonicMs)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static QueuedEvent Create<TPayload>(
        QueuedEventKind kind,
        TPayload payload,
        long monotonicMs)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        return new QueuedEvent(Guid.CreateVersion7(), kind, json, monotonicMs);
    }

    public TPayload? DeserializePayload<TPayload>() =>
        JsonSerializer.Deserialize<TPayload>(PayloadJson, JsonOptions);
}
