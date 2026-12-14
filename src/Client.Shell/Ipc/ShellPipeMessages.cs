using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shared;

namespace Client.Shell.Ipc;

public static class ShellPipeMessageTypes
{
    public const string StateChanged = "StateChanged";
    public const string TimerUpdate = "TimerUpdate";
    public const string ShowMessage = "ShowMessage";
    public const string LoginRequest = "LoginRequest";
    public const string LogoutRequest = "LogoutRequest";
    public const string CallOperator = "CallOperator";

    private static readonly HashSet<string> KnownTypes = new(StringComparer.Ordinal)
    {
        StateChanged,
        TimerUpdate,
        ShowMessage,
        LoginRequest,
        LogoutRequest,
        CallOperator,
    };

    public static bool IsKnown(string? type) =>
        !string.IsNullOrWhiteSpace(type) && KnownTypes.Contains(type);
}

public sealed record ShellPipeEnvelope(string Type, JsonElement Payload)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public TPayload? DeserializePayload<TPayload>() =>
        Payload.Deserialize<TPayload>(JsonOptions);
}

public sealed record PipeStateChangedPayload(
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClientSessionState>))] ClientSessionState State,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClientSessionState>))] ClientSessionState? PreviousState,
    string Reason);

public sealed record PipeTimerUpdatePayload(
    long? RemainingSeconds,
    long? BalanceRupiah,
    string? MemberName);

public sealed record PipeShowMessagePayload(
    string Text,
    DateTimeOffset? ServerTimeUtc);

public sealed record PipeLoginRequestPayload(string Username, string Pin)
{
    public override string ToString() => $"{nameof(PipeLoginRequestPayload)}(Username={Username})";
}

public sealed record PipeLogoutRequestPayload;

public sealed record PipeCallOperatorPayload(string? Message = null);

public static class ShellPipeCodec
{
    public const int MaxLineBytes = 16_384;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string SerializeLoginRequest(PipeLoginRequestPayload payload) =>
        Serialize(ShellPipeMessageTypes.LoginRequest, payload);

    public static string SerializeLogoutRequest() =>
        Serialize(ShellPipeMessageTypes.LogoutRequest, new PipeLogoutRequestPayload());

    public static string SerializeCallOperator(PipeCallOperatorPayload payload) =>
        Serialize(ShellPipeMessageTypes.CallOperator, payload);

    public static string Serialize<TPayload>(string type, TPayload payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);

        var element = JsonSerializer.SerializeToElement(payload, JsonOptions);
        return JsonSerializer.Serialize(new ShellPipeEnvelope(type, element), JsonOptions);
    }

    public static bool TryParse(string? line, out ShellPipeEnvelope? envelope)
    {
        envelope = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        if (Encoding.UTF8.GetByteCount(line) > MaxLineBytes)
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<ShellPipeEnvelope>(line, JsonOptions);
            if (parsed is null
                || !ShellPipeMessageTypes.IsKnown(parsed.Type)
                || parsed.Payload.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            envelope = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
