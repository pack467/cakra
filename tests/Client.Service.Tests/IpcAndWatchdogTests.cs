using System.IO.Pipes;
using System.Text;
using Client.Service.Configuration;
using Client.Service.Connection;
using Client.Service.Ipc;
using Client.Service.Shell;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shared;
using Shared.Protocol;

namespace Client.Service.Tests;

public sealed class IpcAndWatchdogTests : IDisposable
{
    private readonly string tempDir;

    public IpcAndWatchdogTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-client-ipc-tests", Guid.NewGuid().ToString("N"));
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
    public void ShellIpcCodecRoundTripsMessagesAndRejectsMalformedOrOversizedLines()
    {
        var stateLine = ShellIpcCodec.SerializeStateChanged(ClientSessionState.Active, ClientSessionState.Authenticating, "unlocked");
        ShellIpcCodec.TryParse(stateLine, out var stateMsg).Should().BeTrue();
        stateMsg!.Type.Should().Be(ShellIpcMessageTypes.StateChanged);
        var statePayload = stateMsg.DeserializePayload<StateChangedIpcPayload>()!;
        statePayload.State.Should().Be(ClientSessionState.Active);
        statePayload.PreviousState.Should().Be(ClientSessionState.Authenticating);

        var timerLine = ShellIpcCodec.SerializeTimerUpdate(1800, 25000, "Siti");
        ShellIpcCodec.TryParse(timerLine, out var timerMsg).Should().BeTrue();
        var timerPayload = timerMsg!.DeserializePayload<TimerUpdateIpcPayload>()!;
        timerPayload.RemainingSeconds.Should().Be(1800);
        timerPayload.BalanceRupiah.Should().Be(25000);
        timerPayload.MemberName.Should().Be("Siti");

        var showLine = ShellIpcCodec.SerializeShowMessage("Halo warnet", new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero));
        ShellIpcCodec.TryParse(showLine, out var showMsg).Should().BeTrue();
        showMsg!.DeserializePayload<ShowMessageIpcPayload>()!.Text.Should().Be("Halo warnet");

        var loginPayload = new LoginRequestIpcPayload("member1", "998877");
        loginPayload.ToString().Should().NotContain("998877");
        var loginLine = ShellIpcCodec.SerializeLoginRequest(loginPayload);
        ShellIpcCodec.TryParse(loginLine, out var loginMsg).Should().BeTrue();
        loginMsg!.DeserializePayload<LoginRequestIpcPayload>()!.Username.Should().Be("member1");

        var callLine = ShellIpcCodec.SerializeCallOperator(new CallOperatorIpcPayload("Butuh bantuan headset"));
        ShellIpcCodec.TryParse(callLine, out var callMsg).Should().BeTrue();
        callMsg!.Type.Should().Be(ShellIpcMessageTypes.CallOperator);
        callMsg.DeserializePayload<CallOperatorIpcPayload>()!.Message.Should().Be("Butuh bantuan headset");

        // Malformed, empty, unknown type, and oversized (> 16 KiB) lines are rejected safely.
        ShellIpcCodec.TryParse("", out _).Should().BeFalse();
        ShellIpcCodec.TryParse("{not-valid-json", out _).Should().BeFalse();
        ShellIpcCodec.TryParse("""{"type":"UnknownType","payload":{}}""", out _).Should().BeFalse();
        var oversized = new string('A', ShellIpcCodec.MaxLineBytes + 100);
        ShellIpcCodec.TryParse(oversized, out _).Should().BeFalse();
    }

    [Fact]
    [Trait("Platform", "Windows")]
    public async Task NamedPipeShellIpcServerRoundTripsMessagesOverRealWindowsPipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var pipeName = $"Billing.Shell.Test.{Guid.NewGuid():N}";
        using var server = new NamedPipeShellIpcServer(
            new ClientOptions { PipeName = pipeName, KioskGroupName = "NonExistentDevKioskGroup_TestFallback" },
            NullLogger<NamedPipeShellIpcServer>.Instance);

        var receivedLogin = new TaskCompletionSource<LoginRequestIpcPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedLogout = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedCall = new TaskCompletionSource<CallOperatorIpcPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientConnectedFired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClientConnected += _ =>
        {
            clientConnectedFired.TrySetResult();
            return Task.CompletedTask;
        };
        server.LoginRequested += (payload, _) =>
        {
            receivedLogin.TrySetResult(payload);
            return Task.CompletedTask;
        };
        server.LogoutRequested += _ =>
        {
            receivedLogout.TrySetResult();
            return Task.CompletedTask;
        };
        server.CallOperatorRequested += (payload, _) =>
        {
            receivedCall.TrySetResult(payload);
            return Task.CompletedTask;
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cts.Token);

        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, cts.Token);

        using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
        await using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        // Wait briefly for server to accept and attach client stream.
        await WaitUntilAsync(() => server.HasConnectedClient);

        // Server -> Shell messages.
        await server.SendStateChangedAsync(ClientSessionState.Active, ClientSessionState.Locked, "unlock", cts.Token);
        await server.NotifyTimerUpdateAsync(600, 12500, "Rudi", cts.Token);
        await server.NotifyMessageAsync("Pesan tes", null, cts.Token);

        var line1 = await reader.ReadLineAsync(cts.Token);
        var line2 = await reader.ReadLineAsync(cts.Token);
        var line3 = await reader.ReadLineAsync(cts.Token);

        ShellIpcCodec.TryParse(line1!, out var m1).Should().BeTrue();
        m1!.Type.Should().Be(ShellIpcMessageTypes.StateChanged);
        ShellIpcCodec.TryParse(line2!, out var m2).Should().BeTrue();
        m2!.DeserializePayload<TimerUpdateIpcPayload>()!.BalanceRupiah.Should().Be(12500);
        ShellIpcCodec.TryParse(line3!, out var m3).Should().BeTrue();
        m3!.DeserializePayload<ShowMessageIpcPayload>()!.Text.Should().Be("Pesan tes");

        // Shell -> Server messages: malformed line first (must NOT crash server!), then LoginRequest, CallOperator & LogoutRequest.
        await clientConnectedFired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await writer.WriteLineAsync("{broken-json");
        await writer.WriteLineAsync(ShellIpcCodec.SerializeLoginRequest(new LoginRequestIpcPayload("rudi", "1234")));
        await writer.WriteLineAsync(ShellIpcCodec.SerializeCallOperator(new CallOperatorIpcPayload("Tolong cek mouse")));
        await writer.WriteLineAsync(ShellIpcCodec.SerializeLogoutRequest());

        var login = await receivedLogin.Task.WaitAsync(TimeSpan.FromSeconds(5));
        login.Username.Should().Be("rudi");
        var call = await receivedCall.Task.WaitAsync(TimeSpan.FromSeconds(5));
        call.Message.Should().Be("Tolong cek mouse");
        await receivedLogout.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await cts.CancelAsync();
        await serverTask;
    }

    [Fact]
    public async Task ShellWatchdogRelaunchesWithinThreeSecondsAndSendsTamperEventOnShellKilled()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 10, 0, TimeSpan.Zero));
        var fakeExe = Path.Combine(tempDir, "Client.Shell.exe");
        await File.WriteAllTextAsync(fakeExe, "stub");

        var launcher = new FakeShellLauncher();
        var eventSender = new RecordingServerEventSender();
        var options = new ClientOptions { ShellExecutablePath = fakeExe };

        var watchdog = new ShellWatchdog(
            options,
            launcher,
            eventSender,
            clock,
            NullLogger<ShellWatchdog>.Instance);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.RunAsync(cts.Token);

        // First launch succeeds.
        await WaitUntilAsync(() => launcher.LaunchedHandles.Count == 1);
        var proc1 = launcher.LaunchedHandles[0];

        // Kill process 1 -> TamperEvent("ShellKilled") sent and relaunch scheduled within <= 3 seconds.
        proc1.SimulateExit();
        await WaitUntilAsync(() => eventSender.TamperEvents.Count == 1 && watchdog.IsWaitingForRelaunch);
        eventSender.TamperEvents[0].Kind.Should().Be("ShellKilled");
        ShellWatchdog.RelaunchDelay.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(3));

        // Advance FakeTimeProvider by RelaunchDelay -> process 2 launched!
        clock.Advance(ShellWatchdog.RelaunchDelay);
        await WaitUntilAsync(() => launcher.LaunchedHandles.Count == 2);

        await cts.CancelAsync();
        await runTask;
    }

    [Fact]
    public async Task ShellWatchdogDegradesGracefullyWhenExecutableMissingOrDisabledByLauncher()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 10, 0, TimeSpan.Zero));
        var eventSender = new RecordingServerEventSender();

        // 1. Missing executable -> exits immediately without calling launcher.
        var launcher1 = new FakeShellLauncher();
        var wdMissing = new ShellWatchdog(
            new ClientOptions { ShellExecutablePath = Path.Combine(tempDir, "does-not-exist.exe") },
            launcher1,
            eventSender,
            clock,
            NullLogger<ShellWatchdog>.Instance);

        await wdMissing.RunAsync(CancellationToken.None);
        launcher1.LaunchedHandles.Should().BeEmpty();

        // 2. Launcher reports non-SYSTEM / disabled permanently -> exits cleanly without crash loop.
        var fakeExe = Path.Combine(tempDir, "Client.Shell.exe");
        await File.WriteAllTextAsync(fakeExe, "stub");
        var launcher2 = new FakeShellLauncher { DisablePermanently = true };
        var wdDisabled = new ShellWatchdog(
            new ClientOptions { ShellExecutablePath = fakeExe },
            launcher2,
            eventSender,
            clock,
            NullLogger<ShellWatchdog>.Instance);

        await wdDisabled.RunAsync(CancellationToken.None);
        launcher2.LaunchCalls.Should().Be(1);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate() && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(5);
        }

        predicate().Should().BeTrue();
    }

    private sealed class FakeShellProcessHandle(int pid) : IShellProcessHandle
    {
        private readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ProcessId => pid;

        public bool HasExited => exited.Task.IsCompleted;

        public async Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            await exited.Task.WaitAsync(cancellationToken);
        }

        public void SimulateExit() => exited.TrySetResult();

        public void Dispose() => exited.TrySetResult();
    }

    private sealed class FakeShellLauncher : IShellLauncher
    {
        private int nextPid = 1000;

        public bool DisablePermanently { get; set; }

        public int LaunchCalls { get; private set; }

        public List<FakeShellProcessHandle> LaunchedHandles { get; } = [];

        public ShellLaunchResult LaunchInActiveSession(string executablePath)
        {
            LaunchCalls++;
            if (DisablePermanently)
            {
                return new ShellLaunchResult(null, DisabledPermanently: true, SkipReason: "Not running as LocalSystem");
            }

            var handle = new FakeShellProcessHandle(Interlocked.Increment(ref nextPid));
            LaunchedHandles.Add(handle);
            return new ShellLaunchResult(handle, DisabledPermanently: false, SkipReason: null);
        }
    }

    private sealed class RecordingServerEventSender : IServerEventSender
    {
        public List<TamperEvent> TamperEvents { get; } = [];

        public Task SendTamperEventAsync(TamperEvent tamperEvent, CancellationToken cancellationToken = default)
        {
            TamperEvents.Add(tamperEvent);
            return Task.CompletedTask;
        }

        public Task<bool> SendLoginRequestAsync(LoginRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task SendLogoutRequestAsync(LogoutRequest request, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SendChatMessageAsync(ChatMessage message, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
