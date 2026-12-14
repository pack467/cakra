using System.Collections.Concurrent;
using Client.Service.Commands;
using Client.Service.Configuration;
using Client.Service.Connection;
using Client.Service.Pairing;
using Client.Service.Queue;
using Client.Service.Security;
using Client.Service.State;
using Client.Service.Time;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shared;
using Shared.Protocol;
using LockCommand = Shared.Protocol.Lock;

namespace Client.Service.Tests;

public sealed class ServerConnectionTests : IDisposable
{
    private readonly string tempDir;

    public ServerConnectionTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-client-conn-tests", Guid.NewGuid().ToString("N"));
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
    public void ReconnectBackoffPolicyProducesExactBackoffSequence()
    {
        var policy = new ReconnectBackoffPolicy();
        var delays = Enumerable.Range(0, 8)
            .Select(i => policy.NextRetryDelay(new RetryContext { PreviousRetryCount = i }))
            .ToArray();

        delays.Should().Equal(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task ServerConnectionRetriesInitialStartSendsHelloFlushesQueueAndHeartbeatsEveryFiveSeconds()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero));
        var serverClock = new MonotonicServerClock(clock);
        var sm = new SessionStateMachine(NullLogger<SessionStateMachine>.Instance);
        sm.TryTransition(ClientSessionState.Locked, "boot");

        using var offlinePolicy = new OfflinePolicyController(
            sm,
            clock,
            OfflinePolicyMode.GraceThenLock,
            10,
            NullLogger<OfflinePolicyController>.Instance);

        using var queue = new PersistentEventQueue(Path.Combine(tempDir, "queue"), 1000, NullLogger<PersistentEventQueue>.Instance);
        // Pre-queue one TamperEvent while offline before connect.
        await queue.EnqueueAsync(QueuedEvent.Create(QueuedEventKind.TamperEvent, new TamperEvent("ShellKilled", "pre-connect"), 10));

        var transport = new FakeSignalRClientTransport(clock) { FailFirstStartAttempts = 2 };
        var factory = new FakeTransportFactory(transport);
        var shellSink = new RecordingShellSink();

        var options = new ClientOptions { DataDirectory = tempDir, ClientVersion = "1.0.0" };
        using var conn = new ServerConnection(
            options,
            factory,
            sm,
            offlinePolicy,
            serverClock,
            queue,
            shellSink,
            clock,
            NullLogger<ServerConnection>.Instance);

        var executedCommands = new ConcurrentQueue<Guid>();
        var executor = new StubCommandExecutor(cmd =>
        {
            executedCommands.Enqueue(cmd.CommandId);
            return Task.FromResult(new CommandAck(cmd.CommandId, true));
        });

        var creds = new PairedDeviceCredentials(
            Guid.CreateVersion7(),
            "secret-value",
            "https://localhost:5443",
            "AABBCCDD",
            new MachineIdentity("AA:BB:CC:DD:EE:01", "PC-01", "FP01"));

        using var cts = new CancellationTokenSource();
        var runTask = conn.RunAsync(creds, executor, cts.Token);

        // Attempt 1 fails -> backoff 0s (retry immediately), Attempt 2 fails -> backoff 2s!
        await WaitUntilAsync(() => transport.StartAttempts >= 2 && conn.IsWaitingForStartRetry);
        clock.Advance(TimeSpan.FromSeconds(2));

        // Attempt 3 connects -> Hello sent, EventQueue flushed (TamperEvent delivered), initial Heartbeat sent & clock synced!
        await WaitUntilAsync(() => transport.HelloMessages.Count == 1
            && transport.TamperEvents.Count == 1
            && transport.Heartbeats.Count == 1
            && serverClock.IsSynchronized
            && shellSink.TimerUpdates.Count == 1);

        transport.HelloMessages[0].DeviceId.Should().Be(creds.DeviceId);
        transport.HelloMessages[0].MacAddress.Should().Be("AA:BB:CC:DD:EE:01");
        transport.HelloMessages[0].ProtocolVersion.Should().Be(ProtocolConstants.ProtocolVersion);
        queue.Count.Should().Be(0);
        serverClock.IsSynchronized.Should().BeTrue();
        shellSink.TimerUpdates.Should().ContainSingle(t => t.RemainingSeconds == 1200 && t.BalanceRupiah == 10000);

        // Advance 5 seconds -> 2nd Heartbeat sent automatically!
        clock.Advance(TimeSpan.FromSeconds(ProtocolConstants.HeartbeatIntervalSeconds));
        await WaitUntilAsync(() => transport.Heartbeats.Count >= 2);

        // Simulate incoming server command routed to ICommandExecutor.
        var cmdId = Guid.CreateVersion7();
        await transport.SimulateIncomingCommandAsync(new LockCommand(cmdId, clock.GetUtcNow()));
        executedCommands.Should().ContainSingle(id => id == cmdId);

        // Simulate HubException on LoginRequest (e.g. wrong PIN / insufficient balance) -> handled safely, returns to Locked, and notifies Shell!
        transport.ThrowHubExceptionOnLogin = true;
        var loginOk = await conn.SendLoginRequestAsync(new LoginRequest("user", "1234"), cts.Token);
        loginOk.Should().BeFalse();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);
        shellSink.Messages.Should().Contain(m => !string.IsNullOrWhiteSpace(m));

        // Simulate reconnect cycle: Active -> Reconnecting (Offline) -> TamperEvent queued -> Reconnected (restores Active & flushes queue!).
        sm.TryTransition(ClientSessionState.Authenticating, "auth");
        sm.TryTransition(ClientSessionState.Active, "active");

        await transport.SimulateReconnectingAsync();
        sm.CurrentState.Should().Be(ClientSessionState.Offline);

        await conn.SendTamperEventAsync(new TamperEvent("ShellKilled", "during-offline"), cts.Token);
        queue.Count.Should().Be(1);

        await transport.SimulateReconnectedAsync();
        await WaitUntilAsync(() => queue.Count == 0 && transport.TamperEvents.Count == 2);
        sm.CurrentState.Should().Be(ClientSessionState.Active);

        // Exercise TrySendAckAsync, SendLogoutRequestAsync, and queued flush for all event kinds.
        (await conn.TrySendAckAsync(new CommandAck(Guid.CreateVersion7(), true), cts.Token)).Should().BeTrue();
        await conn.SendLogoutRequestAsync(new LogoutRequest(), cts.Token);

        // Simulate unexpected Closed -> offline queuing of Ack, Logout, Chat, Print -> reconnect flushes all!
        await transport.SimulateClosedAsync();
        (await conn.TrySendAckAsync(new CommandAck(Guid.CreateVersion7(), true), cts.Token)).Should().BeFalse();
        await conn.SendLogoutRequestAsync(new LogoutRequest(), cts.Token);
        await queue.EnqueueAsync(QueuedEvent.Create(QueuedEventKind.ChatMessage, new ChatMessage("hi"), 1));
        await queue.EnqueueAsync(QueuedEvent.Create(QueuedEventKind.PrintEvent, new PrintEvent(2, "HP", "doc.pdf"), 2));
        queue.Count.Should().Be(3);

        // Next 5s tick detects Closed and reconnects automatically, flushing all 3 queued items!
        clock.Advance(TimeSpan.FromSeconds(ProtocolConstants.HeartbeatIntervalSeconds));
        await WaitUntilAsync(() => queue.Count == 0);
        transport.LogoutCount.Should().BeGreaterThanOrEqualTo(2);
        transport.ChatCount.Should().Be(1);
        transport.PrintCount.Should().Be(1);

        // Verify HubException during SendTamperEventAsync / TrySendAckAsync / SendLogoutRequestAsync is swallowed safely.
        transport.ThrowHubExceptionOnAll = true;
        (await conn.TrySendAckAsync(new CommandAck(Guid.CreateVersion7(), true), cts.Token)).Should().BeTrue();
        await conn.SendTamperEventAsync(new TamperEvent("Test", "detail"), cts.Token);
        await conn.SendLogoutRequestAsync(new LogoutRequest(), cts.Token);

        await cts.CancelAsync();
        await runTask;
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

    private sealed class FakeTransportFactory(FakeSignalRClientTransport transport) : ISignalRClientTransportFactory
    {
        public ISignalRClientTransport Create(PairedDeviceCredentials credentials, ClientOptions options) => transport;
    }

    private sealed class FakeSignalRClientTransport(FakeTimeProvider clock) : ISignalRClientTransport
    {
        private Func<ServerCommand, Task>? commandHandler;

        public int FailFirstStartAttempts { get; set; }
        public int StartAttempts { get; private set; }
        public bool IsConnected { get; private set; }
        public bool ThrowHubExceptionOnLogin { get; set; }
        public bool ThrowHubExceptionOnAll { get; set; }

        public List<Hello> HelloMessages { get; } = [];
        public List<Heartbeat> Heartbeats { get; } = [];
        public List<TamperEvent> TamperEvents { get; } = [];
        public List<CommandAck> Acks { get; } = [];
        public int LogoutCount { get; private set; }
        public int ChatCount { get; private set; }
        public int PrintCount { get; private set; }

        public event Func<Exception?, Task>? Reconnecting;
        public event Func<string?, Task>? Reconnected;
        public event Func<Exception?, Task>? Closed;

        public void OnCommand(Func<ServerCommand, Task> handler) => commandHandler = handler;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartAttempts++;
            if (StartAttempts <= FailFirstStartAttempts)
            {
                throw new HttpRequestException("Server unavailable");
            }

            IsConnected = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task InvokeHelloAsync(Hello message, CancellationToken cancellationToken)
        {
            HelloMessages.Add(message);
            return Task.CompletedTask;
        }

        public Task<HeartbeatReply> InvokeHeartbeatAsync(Heartbeat message, CancellationToken cancellationToken)
        {
            Heartbeats.Add(message);
            return Task.FromResult(new HeartbeatReply(
                clock.GetUtcNow(),
                new SessionInfo(Guid.CreateVersion7(), clock.GetUtcNow().AddMinutes(-5), 1200, 10000, "Ali")));
        }

        public Task InvokeCommandAckAsync(CommandAck ack, CancellationToken cancellationToken)
        {
            if (ThrowHubExceptionOnAll)
            {
                throw new HubException("Rejected ack");
            }

            Acks.Add(ack);
            return Task.CompletedTask;
        }

        public Task InvokeTamperEventAsync(TamperEvent message, CancellationToken cancellationToken)
        {
            if (ThrowHubExceptionOnAll)
            {
                throw new HubException("Rejected tamper");
            }

            TamperEvents.Add(message);
            return Task.CompletedTask;
        }

        public Task InvokeLoginRequestAsync(LoginRequest message, CancellationToken cancellationToken)
        {
            if (ThrowHubExceptionOnLogin || ThrowHubExceptionOnAll)
            {
                throw new HubException("Client member login is not enabled until Stage 11.");
            }

            return Task.CompletedTask;
        }

        public Task InvokeLogoutRequestAsync(LogoutRequest message, CancellationToken cancellationToken)
        {
            if (ThrowHubExceptionOnAll)
            {
                throw new HubException("Client member logout is not enabled until Stage 11.");
            }

            LogoutCount++;
            return Task.CompletedTask;
        }

        public Task InvokeChatMessageAsync(ChatMessage message, CancellationToken cancellationToken)
        {
            ChatCount++;
            return Task.CompletedTask;
        }

        public Task InvokePrintEventAsync(PrintEvent message, CancellationToken cancellationToken)
        {
            PrintCount++;
            return Task.CompletedTask;
        }

        public async Task SimulateIncomingCommandAsync(ServerCommand command)
        {
            if (commandHandler is not null)
            {
                await commandHandler(command);
            }
        }

        public async Task SimulateReconnectingAsync()
        {
            IsConnected = false;
            if (Reconnecting is not null)
            {
                await Reconnecting(new IOException("Connection dropped"));
            }
        }

        public async Task SimulateReconnectedAsync()
        {
            IsConnected = true;
            if (Reconnected is not null)
            {
                await Reconnected("conn-2");
            }
        }

        public async Task SimulateClosedAsync()
        {
            IsConnected = false;
            if (Closed is not null)
            {
                await Closed(null);
            }
        }

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubCommandExecutor(Func<ServerCommand, Task<CommandAck>> handler) : ICommandExecutor
    {
        public Task<CommandAck> ExecuteAsync(ServerCommand command, CancellationToken cancellationToken = default) =>
            handler(command);
    }

    private sealed class RecordingShellSink : IShellNotificationSink
    {
        public List<string> Messages { get; } = [];
        public List<(long? RemainingSeconds, long? BalanceRupiah, string? MemberName)> TimerUpdates { get; } = [];

        public Task NotifyMessageAsync(string text, DateTimeOffset? serverTimeUtc, CancellationToken cancellationToken = default)
        {
            Messages.Add(text);
            return Task.CompletedTask;
        }

        public Task NotifyTimerUpdateAsync(long? remainingSeconds, long? balanceRupiah, string? memberName, CancellationToken cancellationToken = default)
        {
            TimerUpdates.Add((remainingSeconds, balanceRupiah, memberName));
            return Task.CompletedTask;
        }
    }
}
