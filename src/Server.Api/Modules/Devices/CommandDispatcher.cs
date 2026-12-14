using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Server.Core.Devices;
using Server.Data;
using Shared.Protocol;

namespace Server.Api.Modules.Devices;

public interface IClientCommandSender
{
    Task SendAsync(string connectionId, ServerCommand command, CancellationToken cancellationToken = default);
}

public sealed class SignalRClientCommandSender : IClientCommandSender
{
    private readonly IHubContext<ClientHub, IClientCallbacks> hubContext;

    public SignalRClientCommandSender(IHubContext<ClientHub, IClientCallbacks> hubContext)
    {
        ArgumentNullException.ThrowIfNull(hubContext);
        this.hubContext = hubContext;
    }

    public Task SendAsync(string connectionId, ServerCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(command);

        var client = hubContext.Clients.Client(connectionId);
        return command switch
        {
            SessionStart c => client.SessionStart(c),
            SessionExtended c => client.SessionExtended(c),
            SessionEnd c => client.SessionEnd(c),
            Shared.Protocol.Lock c => client.Lock(c),
            Unlock c => client.Unlock(c),
            Message c => client.Message(c),
            Shutdown c => client.Shutdown(c),
            Restart c => client.Restart(c),
            PolicyUpdate c => client.PolicyUpdate(c),
            UpdateAvailable c => client.UpdateAvailable(c),
            RemoteSessionRequest c => client.RemoteSessionRequest(c),
            _ => throw new NotSupportedException($"Unsupported server command type '{command.GetType().Name}'."),
        };
    }
}

public sealed class CommandIdConflictException : InvalidOperationException
{
    public CommandIdConflictException()
        : base("CommandId is already associated with a different device.")
    {
    }

    public CommandIdConflictException(string message)
        : base(message)
    {
    }

    public CommandIdConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed partial class CommandDispatcher : ICommandDispatcher
{
    public static readonly TimeSpan AckTimeout = TimeSpan.FromSeconds(10);
    public const int MaxDeliveryAttempts = 3;

    private const int MaxErrorLength = 512;

    private readonly IServiceScopeFactory scopeFactory;
    private readonly IClientCommandSender commandSender;
    private readonly ConnectionRegistry connectionRegistry;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<CommandDispatcher> logger;

    private readonly ConcurrentDictionary<(Guid DeviceId, Guid CommandId), TaskCompletionSource<CommandAck>> pendingAcks = new();
    private readonly ConcurrentDictionary<Guid, byte> inFlightCommandIds = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> flushLocks = new();

    public CommandDispatcher(
        IServiceScopeFactory scopeFactory,
        IClientCommandSender commandSender,
        ConnectionRegistry connectionRegistry,
        TimeProvider timeProvider,
        ILogger<CommandDispatcher> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(commandSender);
        ArgumentNullException.ThrowIfNull(connectionRegistry);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.scopeFactory = scopeFactory;
        this.commandSender = commandSender;
        this.connectionRegistry = connectionRegistry;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async Task<DeviceCommandDeliveryResult> SendAsync(
        Guid deviceId,
        ServerCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Enforce server-side bounds (e.g., PowerCommandPolicy 0..3600s) before touching storage.
        var entity = DeviceCommand.FromServerCommand(deviceId, command);

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

            var existing = await db.Commands
                .AsNoTracking()
                .SingleOrDefaultAsync(c => c.Id == command.CommandId, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                return HandleExistingCommand(deviceId, existing);
            }

            db.Commands.Add(entity);
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                // Concurrent duplicate CommandId raced on primary key insert.
                var raced = await db.Commands
                    .AsNoTracking()
                    .SingleOrDefaultAsync(c => c.Id == command.CommandId, cancellationToken)
                    .ConfigureAwait(false);

                if (raced is not null)
                {
                    return HandleExistingCommand(deviceId, raced);
                }

                throw;
            }
        }

        if (!connectionRegistry.IsConnected(deviceId))
        {
            return DeviceCommandDeliveryResult.FromEntity(entity, wasReplay: false);
        }

        return await DeliverWithRetriesAsync(deviceId, command, cancellationToken).ConfigureAwait(false);
    }

    public async Task HandleAckAsync(
        Guid deviceId,
        CommandAck ack,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ack);

        var key = (deviceId, ack.CommandId);
        if (pendingAcks.TryGetValue(key, out var waiter) && waiter.TrySetResult(ack))
        {
            return;
        }

        // Late or unawaited ack: reconcile persisted row if still Pending.
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        var entity = await db.Commands
            .SingleOrDefaultAsync(c => c.Id == ack.CommandId && c.DeviceId == deviceId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null || entity.Status != CommandStatus.Pending)
        {
            return;
        }

        entity.Status = ack.Success ? CommandStatus.Acked : CommandStatus.Failed;
        entity.AckedAt = timeProvider.GetUtcNow();
        entity.Error = ack.Success ? null : TruncateError(ack.Error ?? "Command rejected by client.");
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task FlushPendingCommandsAsync(
        Guid deviceId,
        CancellationToken cancellationToken = default)
    {
        var gate = flushLocks.GetOrAdd(deviceId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<DeviceCommand> pending;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
                pending = await db.Commands
                    .AsNoTracking()
                    .Where(c => c.DeviceId == deviceId && c.Status == CommandStatus.Pending)
                    .OrderBy(c => c.IssuedAt)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (pending.Count == 0)
            {
                return;
            }

            foreach (var row in pending)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var nowUtc = timeProvider.GetUtcNow();
                if (CommandExpiryPolicy.IsExpired(row.Type, row.IssuedAt, nowUtc))
                {
                    await PersistOutcomeAsync(
                        row.Id,
                        CommandStatus.Expired,
                        row.Attempts,
                        ackedAtUtc: null,
                        error: "Command expired while device was offline.",
                        cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (!connectionRegistry.IsConnected(deviceId))
                {
                    break;
                }

                ServerCommand? deserialized;
                try
                {
                    deserialized = JsonSerializer.Deserialize<ServerCommand>(row.PayloadJson, JsonSerializerOptions.Web);
                }
                catch (JsonException ex)
                {
                    LogCommandDeserializeFailed(logger, row.Id, deviceId, ex);
                    deserialized = null;
                }

                if (deserialized is null)
                {
                    await PersistOutcomeAsync(
                        row.Id,
                        CommandStatus.Failed,
                        row.Attempts,
                        ackedAtUtc: null,
                        error: "Failed to deserialize persisted command payload.",
                        cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await DeliverWithRetriesAsync(deviceId, deserialized, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static DeviceCommandDeliveryResult HandleExistingCommand(Guid deviceId, DeviceCommand existing)
    {
        if (existing.DeviceId != deviceId)
        {
            throw new CommandIdConflictException(
                $"CommandId '{existing.Id:D}' already belongs to a different device.");
        }

        return DeviceCommandDeliveryResult.FromEntity(existing, wasReplay: true);
    }

    private async Task<DeviceCommandDeliveryResult> DeliverWithRetriesAsync(
        Guid deviceId,
        ServerCommand command,
        CancellationToken cancellationToken)
    {
        if (!inFlightCommandIds.TryAdd(command.CommandId, 0))
        {
            var current = await LoadCommandResultAsync(command.CommandId, wasReplay: true, cancellationToken)
                .ConfigureAwait(false);
            if (current is not null)
            {
                return current;
            }
        }

        try
        {
            var key = (deviceId, command.CommandId);
            var attemptsPerformed = 0;
            string? lastError = null;

            for (var attempt = 1; attempt <= MaxDeliveryAttempts; attempt++)
            {
                if (!connectionRegistry.TryGetConnectionId(deviceId, out var connectionId))
                {
                    if (attempt == 1)
                    {
                        var pendingResult = await LoadCommandResultAsync(command.CommandId, wasReplay: false, cancellationToken)
                            .ConfigureAwait(false);
                        if (pendingResult is not null)
                        {
                            return pendingResult;
                        }
                    }

                    lastError = "Device disconnected before acknowledgement.";
                    break;
                }

                attemptsPerformed = attempt;
                var waiter = new TaskCompletionSource<CommandAck>(TaskCreationOptions.RunContinuationsAsynchronously);
                pendingAcks[key] = waiter;

                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                    // Create the TimeProvider-backed timer BEFORE calling SendAsync so deterministic
                    // tests advancing FakeTimeProvider after observing SendAsync never race timer registration.
                    await using (var timer = timeProvider.CreateTimer(
                        static state =>
                        {
                            try
                            {
                                ((CancellationTokenSource)state!).Cancel();
                            }
                            catch (ObjectDisposedException)
                            {
                            }
                        },
                        timeoutCts,
                        dueTime: AckTimeout,
                        period: Timeout.InfiniteTimeSpan))
                    {
                        try
                        {
                            await commandSender.SendAsync(connectionId, command, timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            lastError = $"Timed out sending command on attempt {attempt}.";
                            continue;
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            LogCommandDispatchTransportError(logger, command.CommandId, command.GetType().Name, deviceId, attempt, ex);
                            lastError = $"Transport error on attempt {attempt}: {ex.Message}";
                            continue;
                        }

                        CommandAck? ack;
                        try
                        {
                            ack = await waiter.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            lastError = $"Timed out waiting for acknowledgement after {attempt} attempt(s).";
                            continue;
                        }

                        var nowUtc = timeProvider.GetUtcNow();
                        if (ack.Success)
                        {
                            return await PersistOutcomeAsync(
                                command.CommandId,
                                CommandStatus.Acked,
                                attemptsPerformed,
                                nowUtc,
                                error: null,
                                cancellationToken).ConfigureAwait(false);
                        }

                        return await PersistOutcomeAsync(
                            command.CommandId,
                            CommandStatus.Failed,
                            attemptsPerformed,
                            nowUtc,
                            error: ack.Error ?? "Command rejected by client.",
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                finally
                {
                    pendingAcks.TryRemove(KeyValuePair.Create(key, waiter));
                }
            }

            return await PersistOutcomeAsync(
                command.CommandId,
                CommandStatus.Failed,
                attemptsPerformed,
                ackedAtUtc: null,
                error: lastError ?? "Command failed after maximum delivery attempts.",
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            inFlightCommandIds.TryRemove(command.CommandId, out _);
        }
    }

    private async Task<DeviceCommandDeliveryResult?> LoadCommandResultAsync(
        Guid commandId,
        bool wasReplay,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var entity = await db.Commands
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == commandId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : DeviceCommandDeliveryResult.FromEntity(entity, wasReplay);
    }

    private async Task<DeviceCommandDeliveryResult> PersistOutcomeAsync(
        Guid commandId,
        CommandStatus status,
        int attempts,
        DateTimeOffset? ackedAtUtc,
        string? error,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        var entity = await db.Commands
            .SingleAsync(c => c.Id == commandId, cancellationToken)
            .ConfigureAwait(false);

        entity.Status = status;
        entity.Attempts = attempts;
        entity.AckedAt = ackedAtUtc;
        entity.Error = error is null ? null : TruncateError(error);

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return DeviceCommandDeliveryResult.FromEntity(entity, wasReplay: false);
    }

    private static string TruncateError(string error)
    {
        var trimmed = error.Trim();
        return trimmed.Length <= MaxErrorLength ? trimmed : trimmed[..MaxErrorLength];
    }

    [LoggerMessage(
        EventId = 8101,
        Level = LogLevel.Warning,
        Message = "Failed to deserialize pending command {CommandId} for device {DeviceId}")]
    private static partial void LogCommandDeserializeFailed(ILogger logger, Guid commandId, Guid deviceId, Exception exception);

    [LoggerMessage(
        EventId = 8102,
        Level = LogLevel.Warning,
        Message = "Error dispatching command {CommandId} ({CommandType}) to device {DeviceId} on attempt {Attempt}")]
    private static partial void LogCommandDispatchTransportError(
        ILogger logger,
        Guid commandId,
        string commandType,
        Guid deviceId,
        int attempt,
        Exception exception);
}
