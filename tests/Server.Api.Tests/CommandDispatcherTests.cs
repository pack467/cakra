using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Devices;
using Server.Core.Devices;
using Server.Data;
using Shared;
using Shared.Protocol;
using LockCommand = Shared.Protocol.Lock;

namespace Server.Api.Tests;

public sealed class CommandDispatcherTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string connectionString;

    public CommandDispatcherTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-cmd-dispatcher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(tempDir, "cmd.db") }.ToString();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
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

        return Task.CompletedTask;
    }

    [Fact]
    public async Task SendAsyncOnlineCommandAcksOnFirstAttemptAndPersistsState()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-01", "AA:BB:CC:DD:EE:01");
        harness.Registry.Register(deviceId, "conn-1", static () => { });

        harness.Sender.OnSend = (connId, cmd) =>
        {
            connId.Should().Be("conn-1");
            _ = harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(cmd.CommandId, true, null));
            return Task.CompletedTask;
        };

        var commandId = Guid.CreateVersion7();
        var result = await harness.Dispatcher.SendAsync(deviceId, new LockCommand(commandId, clock.GetUtcNow()));

        result.CommandId.Should().Be(commandId);
        result.Status.Should().Be(CommandStatus.Acked);
        result.Attempts.Should().Be(1);
        result.AckedAtUtc.Should().Be(clock.GetUtcNow());
        result.Error.Should().BeNull();
        result.WasIdempotentReplay.Should().BeFalse();

        var persisted = await harness.GetCommandAsync(commandId);
        persisted.Should().NotBeNull();
        persisted!.Status.Should().Be(CommandStatus.Acked);
        persisted.Attempts.Should().Be(1);
    }

    [Fact]
    public async Task SendAsyncRetriesAfterTenSecondsWithSameCommandIdAndSucceedsOnSecondAttempt()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-02", "AA:BB:CC:DD:EE:02");
        harness.Registry.Register(deviceId, "conn-2", static () => { });

        var observedCommandIds = new ConcurrentQueue<Guid>();
        var firstAttemptSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sendCount = 0;

        harness.Sender.OnSend = (connId, cmd) =>
        {
            observedCommandIds.Enqueue(cmd.CommandId);
            var attempt = Interlocked.Increment(ref sendCount);
            if (attempt == 1)
            {
                firstAttemptSent.TrySetResult();
            }
            else if (attempt == 2)
            {
                _ = harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(cmd.CommandId, true, null));
            }

            return Task.CompletedTask;
        };

        var commandId = Guid.CreateVersion7();
        var dispatchTask = harness.Dispatcher.SendAsync(deviceId, new Unlock(commandId, clock.GetUtcNow()));

        await firstAttemptSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(CommandDispatcher.AckTimeout);

        var result = await dispatchTask.WaitAsync(TimeSpan.FromSeconds(5));
        result.Status.Should().Be(CommandStatus.Acked);
        result.Attempts.Should().Be(2);
        observedCommandIds.Should().Equal(commandId, commandId);
    }

    [Fact]
    public async Task SendAsyncMarksFailedAfterThreeTimeouts()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-03", "AA:BB:CC:DD:EE:03");
        harness.Registry.Register(deviceId, "conn-3", static () => { });

        var attemptSignals = new[]
        {
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var sendCount = 0;
        var observedIds = new ConcurrentQueue<Guid>();

        harness.Sender.OnSend = (_, cmd) =>
        {
            observedIds.Enqueue(cmd.CommandId);
            var idx = Interlocked.Increment(ref sendCount) - 1;
            if (idx < attemptSignals.Length)
            {
                attemptSignals[idx].TrySetResult();
            }

            return Task.CompletedTask;
        };

        var commandId = Guid.CreateVersion7();
        var dispatchTask = harness.Dispatcher.SendAsync(deviceId, new LockCommand(commandId, clock.GetUtcNow()));

        for (var i = 0; i < 3; i++)
        {
            await attemptSignals[i].Task.WaitAsync(TimeSpan.FromSeconds(5));
            clock.Advance(CommandDispatcher.AckTimeout);
        }

        var result = await dispatchTask.WaitAsync(TimeSpan.FromSeconds(5));
        result.Status.Should().Be(CommandStatus.Failed);
        result.Attempts.Should().Be(3);
        result.Error.Should().NotBeNullOrWhiteSpace();
        observedIds.Should().Equal(commandId, commandId, commandId);

        var persisted = await harness.GetCommandAsync(commandId);
        persisted!.Status.Should().Be(CommandStatus.Failed);
        persisted.Attempts.Should().Be(3);
    }

    [Fact]
    public async Task SendAsyncExplicitFailureAckMarksFailedImmediatelyWithoutRetrying()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-04", "AA:BB:CC:DD:EE:04");
        harness.Registry.Register(deviceId, "conn-4", static () => { });

        var sendCount = 0;
        harness.Sender.OnSend = (connId, cmd) =>
        {
            Interlocked.Increment(ref sendCount);
            _ = harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(cmd.CommandId, false, "Client refused"));
            return Task.CompletedTask;
        };

        var commandId = Guid.CreateVersion7();
        var result = await harness.Dispatcher.SendAsync(deviceId, new Restart(commandId, clock.GetUtcNow(), 15));

        sendCount.Should().Be(1);
        result.Status.Should().Be(CommandStatus.Failed);
        result.Attempts.Should().Be(1);
        result.Error.Should().Be("Client refused");
    }

    [Fact]
    public async Task SendAsyncIsIdempotentForSameDeviceAndRejectsCrossDeviceCollision()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceA = await harness.SeedDeviceAsync("PC-05A", "AA:BB:CC:DD:EE:05");
        var deviceB = await harness.SeedDeviceAsync("PC-05B", "AA:BB:CC:DD:EE:06");
        harness.Registry.Register(deviceA, "conn-5a", static () => { });

        var sendCount = 0;
        harness.Sender.OnSend = (connId, cmd) =>
        {
            Interlocked.Increment(ref sendCount);
            _ = harness.Dispatcher.HandleAckAsync(deviceA, new CommandAck(cmd.CommandId, true, null));
            return Task.CompletedTask;
        };

        var commandId = Guid.CreateVersion7();
        var first = await harness.Dispatcher.SendAsync(deviceA, new LockCommand(commandId, clock.GetUtcNow()));
        var second = await harness.Dispatcher.SendAsync(deviceA, new LockCommand(commandId, clock.GetUtcNow()));

        sendCount.Should().Be(1);
        first.WasIdempotentReplay.Should().BeFalse();
        second.WasIdempotentReplay.Should().BeTrue();
        second.Status.Should().Be(CommandStatus.Acked);

        var act = () => harness.Dispatcher.SendAsync(deviceB, new LockCommand(commandId, clock.GetUtcNow()));
        await act.Should().ThrowAsync<CommandIdConflictException>();
    }

    [Fact]
    public async Task OfflineQueueExpiresOldMessagesAndFlushesValidCommandsOnReconnect()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-06", "AA:BB:CC:DD:EE:07");

        // Offline queuing returns Pending immediately without invoking sender.
        var sentIds = new ConcurrentQueue<Guid>();
        harness.Sender.OnSend = (connId, cmd) =>
        {
            sentIds.Enqueue(cmd.CommandId);
            _ = harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(cmd.CommandId, true, null));
            return Task.CompletedTask;
        };

        var lockId = Guid.CreateVersion7();
        var messageId = Guid.CreateVersion7();

        var lockResult = await harness.Dispatcher.SendAsync(deviceId, new LockCommand(lockId, clock.GetUtcNow()));
        var messageResult = await harness.Dispatcher.SendAsync(deviceId, new Message(messageId, clock.GetUtcNow(), "Halo"));

        lockResult.Status.Should().Be(CommandStatus.Pending);
        messageResult.Status.Should().Be(CommandStatus.Pending);
        sentIds.Should().BeEmpty();

        // Advance 6 minutes: Message (>5m) expires, Lock (<24h) stays deliverable.
        clock.Advance(TimeSpan.FromMinutes(6));
        harness.Registry.Register(deviceId, "conn-6", static () => { });

        await harness.Dispatcher.FlushPendingCommandsAsync(deviceId);

        sentIds.Should().Equal(lockId);

        var persistedLock = await harness.GetCommandAsync(lockId);
        var persistedMessage = await harness.GetCommandAsync(messageId);
        persistedLock!.Status.Should().Be(CommandStatus.Acked);
        persistedMessage!.Status.Should().Be(CommandStatus.Expired);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3601)]
    public async Task SendAsyncRejectsOutOfRangePowerDelayBeforePersisting(int invalidDelay)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-07", "AA:BB:CC:DD:EE:08");

        var commandId = Guid.CreateVersion7();
        var act = () => harness.Dispatcher.SendAsync(deviceId, new Shutdown(commandId, clock.GetUtcNow(), invalidDelay));

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        (await harness.GetCommandAsync(commandId)).Should().BeNull();
    }

    [Fact]
    public async Task HandleAckReconcilesPendingCommandWithoutActiveWaiterAndRetriesOnTransportException()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-08", "AA:BB:CC:DD:EE:09");

        // 1. Offline command receives a late/unawaited CommandAck -> transitions Pending -> Acked.
        var lateCmdId = Guid.CreateVersion7();
        var pending = await harness.Dispatcher.SendAsync(deviceId, new LockCommand(lateCmdId, clock.GetUtcNow()));
        pending.Status.Should().Be(CommandStatus.Pending);

        await harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(lateCmdId, true, null));
        var reconciled = await harness.GetCommandAsync(lateCmdId);
        reconciled!.Status.Should().Be(CommandStatus.Acked);

        // Idempotent second ack on already-Acked row does nothing.
        await harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(lateCmdId, false, "ignored"));
        (await harness.GetCommandAsync(lateCmdId))!.Status.Should().Be(CommandStatus.Acked);

        // 2. Transport error on attempt 1 retries and succeeds on attempt 2.
        harness.Registry.Register(deviceId, "conn-8", static () => { });
        var attempts = 0;
        harness.Sender.OnSend = (connId, cmd) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new InvalidOperationException("Transient socket failure");
            }

            _ = harness.Dispatcher.HandleAckAsync(deviceId, new CommandAck(cmd.CommandId, true, null));
            return Task.CompletedTask;
        };

        var retryCmdId = Guid.CreateVersion7();
        var retried = await harness.Dispatcher.SendAsync(deviceId, new Unlock(retryCmdId, clock.GetUtcNow()));
        retried.Status.Should().Be(CommandStatus.Acked);
        retried.Attempts.Should().Be(2);
    }

    [Fact]
    public async Task SendAsyncFailsGracefullyWhenDeviceDisconnectsMidRetry()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var harness = await DispatcherHarness.CreateAsync(connectionString, clock);
        var deviceId = await harness.SeedDeviceAsync("PC-09", "AA:BB:CC:DD:EE:10");
        harness.Registry.Register(deviceId, "conn-9", static () => { });

        var firstAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Sender.OnSend = (connId, cmd) =>
        {
            firstAttempt.TrySetResult();
            return Task.CompletedTask;
        };

        var cmdId = Guid.CreateVersion7();
        var task = harness.Dispatcher.SendAsync(deviceId, new LockCommand(cmdId, clock.GetUtcNow()));
        await firstAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Disconnect device before attempt 1 times out, then advance timeout.
        harness.Registry.Unregister(deviceId, "conn-9");
        clock.Advance(CommandDispatcher.AckTimeout);

        var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
        result.Status.Should().Be(CommandStatus.Failed);
        result.Attempts.Should().Be(1);
        result.Error.Should().Contain("disconnected");
    }

    private sealed class RecordingClientCommandSender : IClientCommandSender
    {
        public Func<string, ServerCommand, Task>? OnSend { get; set; }

        public Task SendAsync(string connectionId, ServerCommand command, CancellationToken cancellationToken = default)
        {
            return OnSend is not null
                ? OnSend(connectionId, command)
                : Task.CompletedTask;
        }
    }

    private sealed class DispatcherHarness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;

        private DispatcherHarness(
            ServiceProvider provider,
            ConnectionRegistry registry,
            RecordingClientCommandSender sender,
            CommandDispatcher dispatcher)
        {
            this.provider = provider;
            Registry = registry;
            Sender = sender;
            Dispatcher = dispatcher;
        }

        public ConnectionRegistry Registry { get; }

        public RecordingClientCommandSender Sender { get; }

        public CommandDispatcher Dispatcher { get; }

        public static async Task<DispatcherHarness> CreateAsync(string connectionString, FakeTimeProvider clock)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:Provider"] = DatabaseOptions.SqliteProvider,
                    ["Database:ConnectionString"] = connectionString,
                })
                .Build();

            var services = new ServiceCollection();
            services.AddBillingData(config);
            var provider = services.BuildServiceProvider();

            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
                await db.Database.MigrateAsync();
            }

            var registry = new ConnectionRegistry(clock);
            var sender = new RecordingClientCommandSender();
            var dispatcher = new CommandDispatcher(
                provider.GetRequiredService<IServiceScopeFactory>(),
                sender,
                registry,
                clock,
                NullLogger<CommandDispatcher>.Instance);

            return new DispatcherHarness(provider, registry, sender, dispatcher);
        }

        public async Task<Guid> SeedDeviceAsync(string name, string mac)
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var device = new Device
            {
                Name = name,
                Mac = mac,
                Status = DeviceStatus.Offline,
                CreatedAt = DateTimeOffset.UnixEpoch,
            };
            db.Devices.Add(device);
            await db.SaveChangesAsync();
            return device.Id;
        }

        public async Task<DeviceCommand?> GetCommandAsync(Guid commandId)
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            return await db.Commands.AsNoTracking().SingleOrDefaultAsync(c => c.Id == commandId);
        }

        public async ValueTask DisposeAsync()
        {
            Registry.Dispose();
            await provider.DisposeAsync();
        }
    }
}
