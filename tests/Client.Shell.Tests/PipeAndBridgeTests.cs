using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Client.Shell.Bridge;
using Client.Shell.Configuration;
using Client.Shell.Ipc;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Shared;

namespace Client.Shell.Tests;

public sealed class PipeAndBridgeTests : IDisposable
{
    private readonly string tempDir;

    public PipeAndBridgeTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-shell-ipc-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void ShellOptionsParsesCliAndEnvAndThemeCacheRoundTrips()
    {
        var opts = ShellOptions.Parse(
            ["--pipe=Billing.Shell.Custom", "--dev", "--windowed", "--dev-url", "http://localhost:5173", "--user-data-dir=C:\\tmp\\wv2", "--theme-cache=C:\\tmp\\t.json", "--log-file=C:\\tmp\\s.log"],
            new Dictionary<string, string?>());

        opts.PipeName.Should().Be("Billing.Shell.Custom");
        opts.DevMode.Should().BeTrue();
        opts.Windowed.Should().BeTrue();
        opts.DevWebServerUrl.Should().Be("http://localhost:5173");
        opts.UserDataDirectory.Should().Be("C:\\tmp\\wv2");
        opts.ThemeCachePath.Should().Be("C:\\tmp\\t.json");
        opts.LogFilePath.Should().Be("C:\\tmp\\s.log");
        new SubmitLoginWebPayload("user", "9999").ToString().Should().NotContain("9999");

        var envOpts = ShellOptions.Parse(
            [],
            new Dictionary<string, string?>
            {
                ["Shell__PipeName"] = "Billing.Shell.Env",
                ["Shell__DevMode"] = "true",
                ["Shell__Windowed"] = "true",
            });

        envOpts.PipeName.Should().Be("Billing.Shell.Env");
        envOpts.DevMode.Should().BeTrue();
        envOpts.Windowed.Should().BeTrue();

        // Default production options must have DevMode=false and Windowed=false.
        var defaultOpts = ShellOptions.Parse([], new Dictionary<string, string?>());
        defaultOpts.DevMode.Should().BeFalse();
        defaultOpts.Windowed.Should().BeFalse();
        defaultOpts.PipeName.Should().Be("Billing.Shell");

        // Theme cache round-trip.
        var themePath = Path.Combine(tempDir, "theme.json");
        var store = new ThemeCacheStore(themePath);
        store.Load().CafeName.Should().Be("Cakra Net");

        store.Save(new ShellTheme("Garuda Arena", "/logo.png", "#2563eb"));
        var reloaded = store.Load();
        reloaded.CafeName.Should().Be("Garuda Arena");
        reloaded.LogoUrl.Should().Be("/logo.png");
        reloaded.AccentColor.Should().Be("#2563eb");
    }

    [Fact]
    public void ShellPipeCodecMatchesClientServiceWireFormatAndRejectsInvalidOrOversizedLines()
    {
        // Golden wire JSON matching Client.Service/Ipc/ShellIpcMessages.cs format exactly.
        const string stateJson = """{"type":"StateChanged","payload":{"state":"Active","previousState":"Authenticating","reason":"unlocked"}}""";
        ShellPipeCodec.TryParse(stateJson, out var stateEnv).Should().BeTrue();
        stateEnv!.Type.Should().Be(ShellPipeMessageTypes.StateChanged);
        var state = stateEnv.DeserializePayload<PipeStateChangedPayload>()!;
        state.State.Should().Be(ClientSessionState.Active);
        state.PreviousState.Should().Be(ClientSessionState.Authenticating);
        state.Reason.Should().Be("unlocked");

        const string timerJson = """{"type":"TimerUpdate","payload":{"remainingSeconds":1800,"balanceRupiah":25000,"memberName":"Budi"}}""";
        ShellPipeCodec.TryParse(timerJson, out var timerEnv).Should().BeTrue();
        var timer = timerEnv!.DeserializePayload<PipeTimerUpdatePayload>()!;
        timer.RemainingSeconds.Should().Be(1800);
        timer.BalanceRupiah.Should().Be(25000L);
        timer.MemberName.Should().Be("Budi");

        const string msgJson = """{"type":"ShowMessage","payload":{"text":"Halo","serverTimeUtc":"2026-12-14T16:00:00+00:00"}}""";
        ShellPipeCodec.TryParse(msgJson, out var msgEnv).Should().BeTrue();
        msgEnv!.DeserializePayload<PipeShowMessagePayload>()!.Text.Should().Be("Halo");

        // Shell -> Service outgoing serialization and safe ToString (no PIN leak!).
        var loginPayload = new PipeLoginRequestPayload("andi", "778899");
        loginPayload.ToString().Should().NotContain("778899");
        var loginLine = ShellPipeCodec.SerializeLoginRequest(loginPayload);
        ShellPipeCodec.TryParse(loginLine, out var loginEnv).Should().BeTrue();
        loginEnv!.DeserializePayload<PipeLoginRequestPayload>()!.Username.Should().Be("andi");

        var logoutLine = ShellPipeCodec.SerializeLogoutRequest();
        ShellPipeCodec.TryParse(logoutLine, out var logoutEnv).Should().BeTrue();
        logoutEnv!.Type.Should().Be(ShellPipeMessageTypes.LogoutRequest);

        var callLine = ShellPipeCodec.SerializeCallOperator(new PipeCallOperatorPayload("Butuh headset"));
        ShellPipeCodec.TryParse(callLine, out var callEnv).Should().BeTrue();
        callEnv!.Type.Should().Be(ShellPipeMessageTypes.CallOperator);
        callEnv.DeserializePayload<PipeCallOperatorPayload>()!.Message.Should().Be("Butuh headset");

        // Invalid & oversized lines rejected safely.
        ShellPipeCodec.TryParse("", out _).Should().BeFalse();
        ShellPipeCodec.TryParse("{not-json", out _).Should().BeFalse();
        ShellPipeCodec.TryParse("""{"type":"Unknown","payload":{}}""", out _).Should().BeFalse();
        ShellPipeCodec.TryParse(new string('A', ShellPipeCodec.MaxLineBytes + 1), out _).Should().BeFalse();
    }

    [Fact]
    public void ShellPipeClientReconnectBackoffProducesExactSequence()
    {
        ShellPipeClient.GetReconnectDelay(0).Should().Be(TimeSpan.FromMilliseconds(500));
        ShellPipeClient.GetReconnectDelay(1).Should().Be(TimeSpan.FromSeconds(1));
        ShellPipeClient.GetReconnectDelay(2).Should().Be(TimeSpan.FromSeconds(2));
        ShellPipeClient.GetReconnectDelay(3).Should().Be(TimeSpan.FromSeconds(5));
        ShellPipeClient.GetReconnectDelay(10).Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    [Trait("Platform", "Windows")]
    public async Task ShellPipeClientRoundTripsOverWindowsNamedPipeAndAutoReconnectsAfterDisconnect()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero));
        var pipeName = $"Billing.Shell.ClientTest.{Guid.NewGuid():N}";
        using var pipeClient = new ShellPipeClient(pipeName, clock);

        var statesReceived = new List<PipeStateChangedPayload>();
        var timersReceived = new List<PipeTimerUpdatePayload>();
        var messagesReceived = new List<PipeShowMessagePayload>();
        var connectionEvents = new List<bool>();

        var firstConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotTimer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotMessage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        pipeClient.ConnectionChanged += connected =>
        {
            connectionEvents.Add(connected);
            if (connected)
            {
                if (!firstConnected.Task.IsCompleted)
                {
                    firstConnected.TrySetResult();
                }
                else
                {
                    reconnected.TrySetResult();
                }
            }
            else if (firstConnected.Task.IsCompleted)
            {
                disconnected.TrySetResult();
            }
        };
        pipeClient.StateChangedReceived += p => statesReceived.Add(p);
        pipeClient.TimerUpdateReceived += p =>
        {
            timersReceived.Add(p);
            gotTimer.TrySetResult();
        };
        pipeClient.ShowMessageReceived += p =>
        {
            messagesReceived.Add(p);
            gotMessage.TrySetResult();
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var runTask = pipeClient.RunAsync(cts.Token);

        // 1. Start first pipe server instance -> connect -> exchange messages both ways.
        await using (var server1 = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096))
        {
            var waitConn = server1.WaitForConnectionAsync(cts.Token);
            // Advance clock in case client attempted before server started listening.
            for (var i = 0; i < 5 && !waitConn.IsCompleted; i++)
            {
                await Task.Delay(25);
                if (pipeClient.IsWaitingToReconnect)
                {
                    clock.Advance(TimeSpan.FromSeconds(5));
                }
            }

            await waitConn;
            await firstConnected.Task.WaitAsync(TimeSpan.FromSeconds(5));

            using var reader = new StreamReader(server1, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(server1, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            await writer.WriteLineAsync("""{"type":"StateChanged","payload":{"state":"Active","previousState":"Locked","reason":"unlock"}}""");
            await writer.WriteLineAsync("""{"type":"TimerUpdate","payload":{"remainingSeconds":900,"balanceRupiah":15000,"memberName":"Dina"}}""");
            await writer.WriteLineAsync("""{"type":"ShowMessage","payload":{"text":"Selamat bermain","serverTimeUtc":null}}""");

            await gotTimer.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await gotMessage.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await pipeClient.SendLoginRequestAsync("dina", "4321", cts.Token);
            await pipeClient.SendCallOperatorAsync("Minta minum", cts.Token);
            await pipeClient.SendLogoutRequestAsync(cts.Token);

            var lineLogin = await reader.ReadLineAsync(cts.Token);
            var lineCall = await reader.ReadLineAsync(cts.Token);
            var lineLogout = await reader.ReadLineAsync(cts.Token);

            ShellPipeCodec.TryParse(lineLogin, out var envLogin).Should().BeTrue();
            envLogin!.DeserializePayload<PipeLoginRequestPayload>()!.Username.Should().Be("dina");
            ShellPipeCodec.TryParse(lineCall, out var envCall).Should().BeTrue();
            envCall!.DeserializePayload<PipeCallOperatorPayload>()!.Message.Should().Be("Minta minum");
            ShellPipeCodec.TryParse(lineLogout, out var envLogout).Should().BeTrue();
            envLogout!.Type.Should().Be(ShellPipeMessageTypes.LogoutRequest);
        }

        // 2. Server1 disposed -> client detects disconnect (fail-closed) -> waits backoff -> reconnects to server2!
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pipeClient.IsConnected.Should().BeFalse();

        await using (var server2 = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096))
        {
            var waitConn2 = server2.WaitForConnectionAsync(cts.Token);
            await WaitUntilAsync(() => pipeClient.IsWaitingToReconnect || waitConn2.IsCompleted);
            clock.Advance(TimeSpan.FromSeconds(5));

            await waitConn2.WaitAsync(TimeSpan.FromSeconds(5));
            await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
            pipeClient.IsConnected.Should().BeTrue();
        }

        statesReceived.Should().ContainSingle(s => s.State == ClientSessionState.Active);
        timersReceived.Should().ContainSingle(t => t.BalanceRupiah == 15000);
        messagesReceived.Should().ContainSingle(m => m.Text == "Selamat bermain");
        connectionEvents.Should().ContainInOrder(true, false, true);

        await cts.CancelAsync();
        await runTask;
    }

    [Fact]
    public void WebMessageBridgeHandlesTenMinuteAndOneMinuteWarningsOnceAndResetsOnExtension()
    {
        var postedJson = new List<string>();
        var bridge = new WebMessageBridge(
            new ShellTheme("Cakra Net", null, "#0f172a"),
            devMode: true,
            postJsonToWeb: json => postedJson.Add(json));

        // 15 minutes (900s) -> no warning yet.
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(900, 10000, "Eko"));
        postedJson.Should().NotContain(j => j.Contains("\"AlertWarning\"", StringComparison.Ordinal));

        // 10 minutes (600s) -> triggers 10-minute warning ONCE.
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(600, 10000, "Eko"));
        postedJson.Count(j => j.Contains("\"AlertWarning\"", StringComparison.Ordinal) && j.Contains("\"ten_minutes\"", StringComparison.Ordinal))
            .Should().Be(1);

        // 9 minutes (540s) -> does NOT duplicate 10-minute warning!
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(540, 10000, "Eko"));
        postedJson.Count(j => j.Contains("\"ten_minutes\"", StringComparison.Ordinal)).Should().Be(1);

        // 1 minute (60s) -> triggers 1-minute warning ONCE.
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(60, 10000, "Eko"));
        postedJson.Count(j => j.Contains("\"one_minute\"", StringComparison.Ordinal)).Should().Be(1);
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(45, 10000, "Eko"));
        postedJson.Count(j => j.Contains("\"one_minute\"", StringComparison.Ordinal)).Should().Be(1);

        // Session extended back to 30 minutes (1800s) -> resets thresholds so crossing 600s later triggers again!
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(1800, 20000, "Eko"));
        bridge.HandleTimerUpdate(new PipeTimerUpdatePayload(599, 20000, "Eko"));
        postedJson.Count(j => j.Contains("\"ten_minutes\"", StringComparison.Ordinal)).Should().Be(2);

        // Incoming web messages parsed cleanly; malformed JSON safely ignored.
        var actions = new List<string>();
        bridge.WebReadyReceived += () => actions.Add("ready");
        bridge.LoginSubmitted += (u, _) => actions.Add($"login:{u}");
        bridge.LogoutRequested += () => actions.Add("logout");
        bridge.CallOperatorRequested += msg => actions.Add($"call:{msg}");
        bridge.OverlayCollapsedChanged += collapsed => actions.Add($"collapsed:{collapsed}");
        bridge.LanguageChanged += lang => actions.Add($"lang:{lang}");

        bridge.HandleWebMessage("""{"type":"WebReady","payload":{}}""");
        bridge.HandleWebMessage("""{"type":"SubmitLogin","payload":{"username":"eko","pin":"1234"}}""");
        bridge.HandleWebMessage("""{"type":"RequestLogout","payload":{}}""");
        bridge.HandleWebMessage("""{"type":"CallOperator","payload":{"message":"Bantuan"}}""");
        bridge.HandleWebMessage("""{"type":"SetOverlayCollapsed","payload":{"collapsed":true}}""");
        bridge.HandleWebMessage("""{"type":"ChangeLanguage","payload":{"language":"en"}}""");
        bridge.HandleWebMessage("{broken-json");

        actions.Should().Equal("ready", "login:eko", "logout", "call:Bantuan", "collapsed:True", "lang:en");
        // WebReady pushes full HostSnapshot back to Web!
        postedJson.Should().Contain(j => j.Contains("\"HostSnapshot\"", StringComparison.Ordinal) && j.Contains("\"devMode\":true", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Platform", "Windows")]
    public async Task ShellPipeClientContinuesReadingAfterSubscriberException()
    {
        var pipeName = $"Billing.Shell.Resilience.{Guid.NewGuid():N}";
        var clock = new FakeTimeProvider();
        var logs = new List<string>();
        using var pipeClient = new ShellPipeClient(pipeName, clock, msg => logs.Add(msg));

        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotMessage = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        pipeClient.ConnectionChanged += isConnected =>
        {
            if (isConnected)
            {
                connected.TrySetResult();
            }
        };
        pipeClient.StateChangedReceived += _ => throw new InvalidOperationException("Simulated UI handler error");
        pipeClient.ShowMessageReceived += payload => gotMessage.TrySetResult(payload.Text);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096);
        var waitConn = server.WaitForConnectionAsync(cts.Token);
        var runTask = pipeClient.RunAsync(cts.Token);

        await waitConn.WaitAsync(TimeSpan.FromSeconds(5));
        await connected.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync("""{"type":"StateChanged","payload":{"state":"Locked","previousState":null,"reason":"test"}}""");
        await writer.WriteLineAsync("""{"type":"ShowMessage","payload":{"text":"Tetap jalan","serverTimeUtc":null}}""");

        var message = await gotMessage.Task.WaitAsync(TimeSpan.FromSeconds(5));
        message.Should().Be("Tetap jalan");
        pipeClient.IsConnected.Should().BeTrue();
        logs.Should().Contain(l => l.Contains("Simulated UI handler error", StringComparison.Ordinal));

        await cts.CancelAsync();
        await runTask;
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate() && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(10);
        }

        predicate().Should().BeTrue();
    }
}
