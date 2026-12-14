using System.Text.Json;
using Client.Shell.Configuration;
using Client.Shell.Ipc;
using Shared;

namespace Client.Shell.Bridge;

/// <summary>
/// Manages typed JSON postMessage communication between WPF host and React WebView2 UI,
/// plus deterministic 10-minute (600s) and 1-minute (60s) remaining-time warning notifications.
/// </summary>
public sealed class WebMessageBridge
{
    public const long TenMinuteWarningSeconds = 600;
    public const long OneMinuteWarningSeconds = 60;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Lock sync = new();
    private readonly Action<string> postJsonToWeb;
    private readonly bool devMode;

    private ShellTheme theme;
    private ClientSessionState currentState = ClientSessionState.Locked;
    private bool pipeConnected;
    private long? remainingSeconds;
    private long? balanceRupiah;
    private string? memberName;
    private bool tenMinuteWarningFired;
    private bool oneMinuteWarningFired;

    public WebMessageBridge(
        ShellTheme initialTheme,
        bool devMode,
        Action<string> postJsonToWeb)
    {
        ArgumentNullException.ThrowIfNull(initialTheme);
        ArgumentNullException.ThrowIfNull(postJsonToWeb);

        theme = initialTheme;
        this.devMode = devMode;
        this.postJsonToWeb = postJsonToWeb;
    }

    public event Action? WebReadyReceived;

    public event Action<string, string>? LoginSubmitted;

    public event Action? LogoutRequested;

    public event Action<string?>? CallOperatorRequested;

    public event Action<bool>? OverlayCollapsedChanged;

    public event Action<string>? LanguageChanged;

    public HostSnapshotPayload GetSnapshot()
    {
        lock (sync)
        {
            return new HostSnapshotPayload(
                currentState,
                pipeConnected,
                remainingSeconds,
                balanceRupiah,
                memberName,
                theme,
                devMode);
        }
    }

    public void UpdateTheme(ShellTheme newTheme)
    {
        ArgumentNullException.ThrowIfNull(newTheme);
        lock (sync)
        {
            theme = newTheme;
        }

        PushSnapshot();
    }

    public void HandlePipeConnectionChanged(bool connected)
    {
        lock (sync)
        {
            pipeConnected = connected;
            if (!connected)
            {
                currentState = ClientSessionState.Offline;
            }
        }

        PushSnapshot();
    }

    public void HandleStateChanged(PipeStateChangedPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        lock (sync)
        {
            currentState = payload.State;
            if (payload.State is ClientSessionState.Locked or ClientSessionState.Closing)
            {
                remainingSeconds = null;
                balanceRupiah = null;
                memberName = null;
                tenMinuteWarningFired = false;
                oneMinuteWarningFired = false;
            }
        }

        PushSnapshot();
    }

    public void HandleTimerUpdate(PipeTimerUpdatePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        AlertWarningWebPayload? warningToEmit = null;

        lock (sync)
        {
            remainingSeconds = payload.RemainingSeconds;
            balanceRupiah = payload.BalanceRupiah;
            memberName = payload.MemberName;

            if (payload.RemainingSeconds is { } secs)
            {
                if (secs > TenMinuteWarningSeconds)
                {
                    tenMinuteWarningFired = false;
                    oneMinuteWarningFired = false;
                }
                else if (secs > OneMinuteWarningSeconds)
                {
                    oneMinuteWarningFired = false;
                }

                if (secs > 0 && secs <= OneMinuteWarningSeconds && !oneMinuteWarningFired)
                {
                    oneMinuteWarningFired = true;
                    tenMinuteWarningFired = true;
                    warningToEmit = new AlertWarningWebPayload("one_minute", secs);
                }
                else if (secs > OneMinuteWarningSeconds && secs <= TenMinuteWarningSeconds && !tenMinuteWarningFired)
                {
                    tenMinuteWarningFired = true;
                    warningToEmit = new AlertWarningWebPayload("ten_minutes", secs);
                }
            }
        }

        PostEnvelope(
            HostToWebMessageTypes.TimerUpdated,
            new TimerUpdatedWebPayload(payload.RemainingSeconds, payload.BalanceRupiah, payload.MemberName));

        if (warningToEmit is not null)
        {
            PostEnvelope(HostToWebMessageTypes.AlertWarning, warningToEmit);
        }
    }

    public void HandleOperatorMessage(PipeShowMessagePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        PostEnvelope(
            HostToWebMessageTypes.OperatorMessage,
            new OperatorMessageWebPayload(payload.Text, payload.ServerTimeUtc));
    }

    public void PushLoginFeedback(bool loading, string? errorCode, string? message) =>
        PostEnvelope(HostToWebMessageTypes.LoginFeedback, new LoginFeedbackWebPayload(loading, errorCode, message));

    public void PushSnapshot() =>
        PostEnvelope(HostToWebMessageTypes.HostSnapshot, GetSnapshot());

    public void HandleWebMessage(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return;
        }

        WebBridgeEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<WebBridgeEnvelope>(rawJson, JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Type))
        {
            return;
        }

        switch (envelope.Type)
        {
            case WebToHostMessageTypes.WebReady:
                WebReadyReceived?.Invoke();
                PushSnapshot();
                break;

            case WebToHostMessageTypes.SubmitLogin:
                var login = envelope.DeserializePayload<SubmitLoginWebPayload>();
                if (login is not null
                    && !string.IsNullOrWhiteSpace(login.Username)
                    && !string.IsNullOrWhiteSpace(login.Pin))
                {
                    LoginSubmitted?.Invoke(login.Username.Trim(), login.Pin);
                }

                break;

            case WebToHostMessageTypes.RequestLogout:
                LogoutRequested?.Invoke();
                break;

            case WebToHostMessageTypes.CallOperator:
                var call = envelope.DeserializePayload<CallOperatorWebPayload>();
                CallOperatorRequested?.Invoke(call?.Message);
                break;

            case WebToHostMessageTypes.SetOverlayCollapsed:
                var collapsed = envelope.DeserializePayload<SetOverlayCollapsedWebPayload>();
                if (collapsed is not null)
                {
                    OverlayCollapsedChanged?.Invoke(collapsed.Collapsed);
                }

                break;

            case WebToHostMessageTypes.ChangeLanguage:
                var lang = envelope.DeserializePayload<ChangeLanguageWebPayload>();
                if (lang is not null && !string.IsNullOrWhiteSpace(lang.Language))
                {
                    LanguageChanged?.Invoke(lang.Language.Trim());
                }

                break;
        }
    }

    private void PostEnvelope<TPayload>(string type, TPayload payload)
    {
        var element = JsonSerializer.SerializeToElement(payload, JsonOptions);
        var json = JsonSerializer.Serialize(new WebBridgeEnvelope(type, element), JsonOptions);
        postJsonToWeb(json);
    }
}
