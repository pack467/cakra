using System.Text.Json;
using System.Text.Json.Serialization;
using Client.Shell.Configuration;
using Shared;

namespace Client.Shell.Bridge;

public static class HostToWebMessageTypes
{
    public const string HostSnapshot = "HostSnapshot";
    public const string TimerUpdated = "TimerUpdated";
    public const string OperatorMessage = "OperatorMessage";
    public const string LoginFeedback = "LoginFeedback";
    public const string AlertWarning = "AlertWarning";
}

public static class WebToHostMessageTypes
{
    public const string WebReady = "WebReady";
    public const string SubmitLogin = "SubmitLogin";
    public const string RequestLogout = "RequestLogout";
    public const string CallOperator = "CallOperator";
    public const string SetOverlayCollapsed = "SetOverlayCollapsed";
    public const string ChangeLanguage = "ChangeLanguage";
}

public sealed record WebBridgeEnvelope(string Type, JsonElement Payload)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public TPayload? DeserializePayload<TPayload>() =>
        Payload.Deserialize<TPayload>(JsonOptions);
}

public sealed record HostSnapshotPayload(
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClientSessionState>))] ClientSessionState State,
    bool PipeConnected,
    long? RemainingSeconds,
    long? BalanceRupiah,
    string? MemberName,
    ShellTheme Theme,
    bool DevMode);

public sealed record TimerUpdatedWebPayload(
    long? RemainingSeconds,
    long? BalanceRupiah,
    string? MemberName);

public sealed record OperatorMessageWebPayload(
    string Text,
    DateTimeOffset? ServerTimeUtc);

public sealed record LoginFeedbackWebPayload(
    bool Loading,
    string? ErrorCode,
    string? Message);

public sealed record AlertWarningWebPayload(
    string Threshold,
    long RemainingSeconds);

public sealed record SubmitLoginWebPayload(string Username, string Pin)
{
    public override string ToString() => $"{nameof(SubmitLoginWebPayload)}(Username={Username})";
}

public sealed record CallOperatorWebPayload(string? Message = null);

public sealed record SetOverlayCollapsedWebPayload(bool Collapsed);

public sealed record ChangeLanguageWebPayload(string Language);
