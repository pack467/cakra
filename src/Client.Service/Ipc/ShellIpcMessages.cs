using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shared;

namespace Client.Service.Ipc;

public static class ShellIpcMessageTypes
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

public sealed record ShellIpcEnvelope(string Type, JsonElement Payload)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public TPayload? DeserializePayload<TPayload>() =>
        Payload.Deserialize<TPayload>(JsonOptions);
}

public sealed record StateChangedIpcPayload(
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClientSessionState>))] ClientSessionState State,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClientSessionState>))] ClientSessionState? PreviousState,
    string Reason);

public sealed record TimerUpdateIpcPayload(
    long? RemainingSeconds,
    long? BalanceRupiah,
    string? MemberName);

public sealed record ShowMessageIpcPayload(
    string Text,
    DateTimeOffset? ServerTimeUtc);

public sealed record LoginRequestIpcPayload(string Username, string Pin)
{
    public override string ToString() => $"{nameof(LoginRequestIpcPayload)}(Username={Username})";
}

public sealed record LogoutRequestIpcPayload;

public sealed record CallOperatorIpcPayload(string? Message = null);

public static class ShellIpcCodec
{
    public const int MaxLineBytes = 16_384;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string SerializeStateChanged(
        ClientSessionState state,
        ClientSessionState? previousState,
        string reason) =>
        Serialize(ShellIpcMessageTypes.StateChanged, new StateChangedIpcPayload(state, previousState, reason));

    public static string SerializeTimerUpdate(
        long? remainingSeconds,
        long? balanceRupiah,
        string? memberName) =>
        Serialize(ShellIpcMessageTypes.TimerUpdate, new TimerUpdateIpcPayload(remainingSeconds, balanceRupiah, memberName));

    public static string SerializeShowMessage(string text, DateTimeOffset? serverTimeUtc) =>
        Serialize(ShellIpcMessageTypes.ShowMessage, new ShowMessageIpcPayload(text, serverTimeUtc));

    public static string SerializeLoginRequest(LoginRequestIpcPayload payload) =>
        Serialize(ShellIpcMessageTypes.LoginRequest, payload);

    public static string SerializeLogoutRequest() =>
        Serialize(ShellIpcMessageTypes.LogoutRequest, new LogoutRequestIpcPayload());

    public static string SerializeCallOperator(CallOperatorIpcPayload payload) =>
        Serialize(ShellIpcMessageTypes.CallOperator, payload);

    public static string Serialize<TPayload>(string type, TPayload payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);

        var element = JsonSerializer.SerializeToElement(payload, JsonOptions);
        return JsonSerializer.Serialize(new ShellIpcEnvelope(type, element), JsonOptions);
    }

    public static bool TryParse(string? line, out ShellIpcEnvelope? envelope)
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
            var parsed = JsonSerializer.Deserialize<ShellIpcEnvelope>(line, JsonOptions);
            if (parsed is null
                || !ShellIpcMessageTypes.IsKnown(parsed.Type)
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
