using System.Text;
using System.Text.Json;
using Client.Service.Commands;
using Client.Service.Configuration;
using Client.Service.Queue;
using Client.Service.State;
using Client.Service.Time;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shared;
using Shared.Protocol;
using LockCommand = Shared.Protocol.Lock;

namespace Client.Service.Tests;

public sealed class QueueAndCommandExecutorTests : IDisposable
{
    private readonly string tempDir;

    public QueueAndCommandExecutorTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-client-qcmd-tests", Guid.NewGuid().ToString("N"));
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
    public async Task PersistentEventQueueSurvivesRestartPreservesFifoToleratesCorruptTailAndEnforcesCapacity()
    {
        var queueDir = Path.Combine(tempDir, "queue");
        var q1 = new PersistentEventQueue(queueDir, maxEntries: 3, NullLogger<PersistentEventQueue>.Instance);

        var e1 = QueuedEvent.Create(QueuedEventKind.TamperEvent, new TamperEvent("ShellKilled", "1"), 100);
        var e2 = QueuedEvent.Create(QueuedEventKind.CommandAck, new CommandAck(Guid.CreateVersion7(), true), 200);
        var e3 = QueuedEvent.Create(QueuedEventKind.LogoutRequest, new LogoutRequest(), 300);
        var e4 = QueuedEvent.Create(QueuedEventKind.TamperEvent, new TamperEvent("ShellKilled", "4"), 400);

        await q1.EnqueueAsync(e1);
        await q1.EnqueueAsync(e2);
        await q1.EnqueueAsync(e3);
        // Capacity = 3 -> enqueuing e4 evicts oldest (e1) FIFO.
        await q1.EnqueueAsync(e4);
        q1.Count.Should().Be(3);

        // Simulate power cut leaving a truncated/corrupt trailing line on disk.
        await File.AppendAllTextAsync(q1.QueueFilePath, "{\"id\":\"corrupt-half-written", Encoding.UTF8);

        // Restart process: new queue instance loads exact surviving FIFO entries [e2, e3, e4].
        var q2 = new PersistentEventQueue(queueDir, maxEntries: 3, NullLogger<PersistentEventQueue>.Instance);
        var snapshot = await q2.SnapshotAsync();
        snapshot.Select(x => x.Id).Should().Equal(e2.Id, e3.Id, e4.Id);

        // Flush succeeds for first item only (e2), fails on e3 -> removes ONLY e2 and keeps [e3, e4]!
        var delivered = new List<Guid>();
        var flushed = await q2.FlushAsync((item, _) =>
        {
            if (item.Id == e2.Id)
            {
                delivered.Add(item.Id);
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        });

        flushed.Should().Be(1);
        delivered.Should().Equal(e2.Id);
        q2.Count.Should().Be(2);

        // Reload again to prove disk state matches [e3, e4].
        var q3 = new PersistentEventQueue(queueDir, maxEntries: 3, NullLogger<PersistentEventQueue>.Instance);
        (await q3.SnapshotAsync()).Select(x => x.Id).Should().Equal(e3.Id, e4.Id);

        // Full flush clears remaining 2 items.
        var flushedRest = await q3.FlushAsync((item, _) =>
        {
            delivered.Add(item.Id);
            return Task.FromResult(true);
        });
        flushedRest.Should().Be(2);
        q3.Count.Should().Be(0);
    }

    [Fact]
    public async Task CommandDeduplicationStorePersistsAndEvictsBeyond200Entries()
    {
        var cachePath = Path.Combine(tempDir, "command-cache.json");
        var store1 = new CommandDeduplicationStore(cachePath, maxEntries: 200);

        var ids = new List<Guid>();
        for (var i = 0; i < 205; i++)
        {
            var id = Guid.CreateVersion7();
            ids.Add(id);
            await store1.RecordAsync(new CommandAck(id, true, null));
        }

        store1.Count.Should().Be(200);
        // First 5 were evicted; last 200 remain.
        store1.TryGet(ids[0], out _).Should().BeFalse();
        store1.TryGet(ids[4], out _).Should().BeFalse();
        store1.TryGet(ids[5], out _).Should().BeTrue();
        store1.TryGet(ids[204], out _).Should().BeTrue();

        // Reload after restart verifies persistence.
        var store2 = new CommandDeduplicationStore(cachePath, maxEntries: 200);
        store2.Count.Should().Be(200);
        store2.TryGet(ids[5], out var persisted).Should().BeTrue();
        persisted.Success.Should().BeTrue();
    }

    [Fact]
    public async Task CommandExecutorHandlesIdempotencyAllCommandsPowerNoticeDelayAndOfflineAckQueue()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 30, 0, TimeSpan.Zero));
        var serverClock = new MonotonicServerClock(clock);
        serverClock.Sync(clock.GetUtcNow(), clock.GetTimestamp(), clock.GetTimestamp());

        var sm = new SessionStateMachine(NullLogger<SessionStateMachine>.Instance);
        sm.TryTransition(ClientSessionState.Locked, "boot");

        using var offlinePolicy = new OfflinePolicyController(
            sm,
            clock,
            OfflinePolicyMode.GraceThenLock,
            10,
            NullLogger<OfflinePolicyController>.Instance);

        var queue = new PersistentEventQueue(Path.Combine(tempDir, "queue"), 1000, NullLogger<PersistentEventQueue>.Instance);
        var dedup = new CommandDeduplicationStore(Path.Combine(tempDir, "command-cache.json"), 200);
        var power = new RecordingPowerController();
        var ackSender = new RecordingAckSender { IsOnline = true };
        var shellSink = new RecordingShellNotificationSink();

        using var executor = new CommandExecutor(
            sm,
            offlinePolicy,
            serverClock,
            dedup,
            queue,
            power,
            ackSender,
            shellSink,
            clock,
            NullLogger<CommandExecutor>.Instance);

        // 1. Unlock transitions Locked -> Authenticating -> Active.
        var unlockId = Guid.CreateVersion7();
        var unlockAck = await executor.ExecuteAsync(new Unlock(unlockId, clock.GetUtcNow()));
        unlockAck.Success.Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Active);

        // 2. Message forwards to Shell; duplicate CommandId does NOT forward twice, but resends ACK!
        var msgId = Guid.CreateVersion7();
        await executor.ExecuteAsync(new Message(msgId, clock.GetUtcNow(), "Halo player"));
        await executor.ExecuteAsync(new Message(msgId, clock.GetUtcNow(), "Halo player"));
        shellSink.Messages.Should().ContainSingle(m => m == "Halo player");
        ackSender.SentAcks.Count(a => a.CommandId == msgId).Should().Be(2);

        // 3. Invalid power delay (-5) rejected by PowerCommandValidator without calling IPowerController.
        var badShutdown = await executor.ExecuteAsync(new Shutdown(Guid.CreateVersion7(), clock.GetUtcNow(), -5));
        badShutdown.Success.Should().BeFalse();
        power.Calls.Should().BeEmpty();

        // 4. Valid Restart with delay 0 enforces minimum 10-second notice delay via TimeProvider before invoking IPowerController!
        var restartAck = await executor.ExecuteAsync(new Restart(Guid.CreateVersion7(), clock.GetUtcNow(), DelaySeconds: 0));
        restartAck.Success.Should().BeTrue();
        shellSink.Messages.Should().Contain(m => m.Contains("10", StringComparison.Ordinal));
        clock.Advance(TimeSpan.FromSeconds(9));
        power.Calls.Should().BeEmpty();
        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => power.Calls.Count == 1);
        power.Calls.Should().Equal("Restart");

        // 5. SessionStart / SessionExtended / SessionEnd / PolicyUpdate / Shutdown / DryRunPowerController / Unsupported commands.
        var sessionInfo = new SessionInfo(Guid.CreateVersion7(), clock.GetUtcNow(), 3600, 15000, "Budi");
        (await executor.ExecuteAsync(new SessionStart(Guid.CreateVersion7(), clock.GetUtcNow(), sessionInfo))).Success.Should().BeTrue();
        shellSink.TimerUpdates.Should().ContainSingle(t => t.RemainingSeconds == 3600 && t.BalanceRupiah == 15000 && t.MemberName == "Budi");

        sm.TryTransition(ClientSessionState.Expiring, "low");
        var extInfo = new SessionInfo(sessionInfo.SessionId, clock.GetUtcNow(), 7200, 30000, "Budi");
        (await executor.ExecuteAsync(new SessionExtended(Guid.CreateVersion7(), clock.GetUtcNow(), extInfo))).Success.Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Active);

        (await executor.ExecuteAsync(new SessionEnd(Guid.CreateVersion7(), clock.GetUtcNow(), sessionInfo.SessionId))).Success.Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);

        var shutdownAck = await executor.ExecuteAsync(new Shutdown(Guid.CreateVersion7(), clock.GetUtcNow(), DelaySeconds: 12));
        shutdownAck.Success.Should().BeTrue();
        clock.Advance(TimeSpan.FromSeconds(12));
        await WaitUntilAsync(() => power.Calls.Count == 2);
        power.Calls[1].Should().Be("Shutdown");

        // DryRunPowerController logs cleanly without invoking OS shutdown/restart.
        var dryRun = new DryRunPowerController(NullLogger<DryRunPowerController>.Instance);
        await dryRun.ShutdownAsync("test-shutdown");
        await dryRun.RestartAsync("test-restart");

        using var policyDoc = JsonDocument.Parse("""{"offlinePolicy":"LockImmediately","offlineGraceMinutes":5}""");
        (await executor.ExecuteAsync(new PolicyUpdate(Guid.CreateVersion7(), clock.GetUtcNow(), 1, policyDoc.RootElement))).Success.Should().BeTrue();
        offlinePolicy.Mode.Should().Be(OfflinePolicyMode.LockImmediately);
        offlinePolicy.GraceMinutes.Should().Be(5);

        var updAck = await executor.ExecuteAsync(new UpdateAvailable(Guid.CreateVersion7(), clock.GetUtcNow(), "2.0.0", new Uri("https://localhost/upd.msi")));
        updAck.Success.Should().BeFalse();
        updAck.Error.Should().Contain("not supported");

        var remoteAck = await executor.ExecuteAsync(new RemoteSessionRequest(Guid.CreateVersion7(), clock.GetUtcNow(), Guid.CreateVersion7()));
        remoteAck.Success.Should().BeFalse();
        remoteAck.Error.Should().Contain("not supported");

        // 6. Lock while offline queues CommandAck in PersistentEventQueue!
        ackSender.IsOnline = false;
        var lockId = Guid.CreateVersion7();
        var lockAck = await executor.ExecuteAsync(new LockCommand(lockId, clock.GetUtcNow()));
        lockAck.Success.Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);
        queue.Count.Should().Be(1);
        var queued = (await queue.SnapshotAsync())[0];
        queued.Kind.Should().Be(QueuedEventKind.CommandAck);
        queued.DeserializePayload<CommandAck>()!.CommandId.Should().Be(lockId);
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

    private sealed class RecordingPowerController : IPowerController
    {
        public List<string> Calls { get; } = [];

        public Task ShutdownAsync(string reason, CancellationToken cancellationToken = default)
        {
            Calls.Add("Shutdown");
            return Task.CompletedTask;
        }

        public Task RestartAsync(string reason, CancellationToken cancellationToken = default)
        {
            Calls.Add("Restart");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingAckSender : ICommandAckSender
    {
        public bool IsOnline { get; set; } = true;
        public List<CommandAck> SentAcks { get; } = [];

        public Task<bool> TrySendAckAsync(CommandAck ack, CancellationToken cancellationToken = default)
        {
            if (!IsOnline)
            {
                return Task.FromResult(false);
            }

            SentAcks.Add(ack);
            return Task.FromResult(true);
        }
    }

    private sealed class RecordingShellNotificationSink : IShellNotificationSink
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
