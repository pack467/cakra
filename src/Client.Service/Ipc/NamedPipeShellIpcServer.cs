using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Client.Service.Commands;
using Client.Service.Configuration;
using Microsoft.Extensions.Logging;
using Shared;

namespace Client.Service.Ipc;

public interface IShellIpcServer : IShellNotificationSink
{
    bool HasConnectedClient { get; }

    event Func<CancellationToken, Task>? ClientConnected;

    event Func<LoginRequestIpcPayload, CancellationToken, Task>? LoginRequested;

    event Func<CancellationToken, Task>? LogoutRequested;

    event Func<CallOperatorIpcPayload, CancellationToken, Task>? CallOperatorRequested;

    Task RunAsync(CancellationToken stoppingToken);

    Task SendStateChangedAsync(
        ClientSessionState state,
        ClientSessionState? previousState,
        string reason,
        CancellationToken cancellationToken = default);
}

public sealed partial class NamedPipeShellIpcServer : IShellIpcServer, IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly ClientOptions options;
    private readonly ILogger<NamedPipeShellIpcServer> logger;
    private readonly SemaphoreSlim writeGate = new(1, 1);

    private StreamWriter? activeWriter;
    private volatile bool hasConnectedClient;
    private bool disposed;

    public NamedPipeShellIpcServer(
        ClientOptions options,
        ILogger<NamedPipeShellIpcServer> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        this.options = options;
        this.logger = logger;
    }

    public bool HasConnectedClient => hasConnectedClient;

    public event Func<CancellationToken, Task>? ClientConnected;

    public event Func<LoginRequestIpcPayload, CancellationToken, Task>? LoginRequested;

    public event Func<CancellationToken, Task>? LogoutRequested;

    public event Func<CallOperatorIpcPayload, CancellationToken, Task>? CallOperatorRequested;

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var pipeName = string.IsNullOrWhiteSpace(options.PipeName) ? "Billing.Shell" : options.PipeName.Trim();
        LogIpcListening(logger, pipeName);

        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreateSecuredPipeServer(pipeName);
                await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
                LogShellConnected(logger, pipeName);

                await HandleClientLoopAsync(pipe, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPipeLoopError(logger, pipeName, ex);
            }
            finally
            {
                await ClearActiveWriterAsync().ConfigureAwait(false);
                if (pipe is not null)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    public Task SendStateChangedAsync(
        ClientSessionState state,
        ClientSessionState? previousState,
        string reason,
        CancellationToken cancellationToken = default) =>
        SendLineAsync(ShellIpcCodec.SerializeStateChanged(state, previousState, reason), cancellationToken);

    public Task NotifyMessageAsync(
        string text,
        DateTimeOffset? serverTimeUtc,
        CancellationToken cancellationToken = default) =>
        SendLineAsync(ShellIpcCodec.SerializeShowMessage(text, serverTimeUtc), cancellationToken);

    public Task NotifyTimerUpdateAsync(
        long? remainingSeconds,
        long? balanceRupiah,
        string? memberName,
        CancellationToken cancellationToken = default) =>
        SendLineAsync(ShellIpcCodec.SerializeTimerUpdate(remainingSeconds, balanceRupiah, memberName), cancellationToken);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        writeGate.Dispose();
    }

    private async Task HandleClientLoopAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, Utf8NoBom, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };

        await writeGate.WaitAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            activeWriter = writer;
            hasConnectedClient = true;
        }
        finally
        {
            writeGate.Release();
        }

        if (ClientConnected is not null)
        {
            try
            {
                await ClientConnected(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogIncomingDispatchError(logger, "ClientConnected", ex);
            }
        }

        while (pipe.IsConnected && !stoppingToken.IsCancellationRequested)
        {
            var line = await ReadBoundedLineAsync(reader, stoppingToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!ShellIpcCodec.TryParse(line, out var envelope) || envelope is null)
            {
                LogInvalidIpcMessage(logger, line.Length);
                continue;
            }

            await DispatchIncomingMessageAsync(envelope, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task DispatchIncomingMessageAsync(ShellIpcEnvelope envelope, CancellationToken stoppingToken)
    {
        try
        {
            switch (envelope.Type)
            {
                case ShellIpcMessageTypes.LoginRequest:
                    var login = envelope.DeserializePayload<LoginRequestIpcPayload>();
                    if (login is not null
                        && !string.IsNullOrWhiteSpace(login.Username)
                        && !string.IsNullOrWhiteSpace(login.Pin)
                        && LoginRequested is not null)
                    {
                        await LoginRequested(login, stoppingToken).ConfigureAwait(false);
                    }

                    break;

                case ShellIpcMessageTypes.LogoutRequest:
                    if (LogoutRequested is not null)
                    {
                        await LogoutRequested(stoppingToken).ConfigureAwait(false);
                    }

                    break;

                case ShellIpcMessageTypes.CallOperator:
                    if (CallOperatorRequested is not null)
                    {
                        var call = envelope.DeserializePayload<CallOperatorIpcPayload>() ?? new CallOperatorIpcPayload();
                        await CallOperatorRequested(call, stoppingToken).ConfigureAwait(false);
                    }

                    break;

                default:
                    LogInvalidIpcMessage(logger, envelope.Type.Length);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogIncomingDispatchError(logger, envelope.Type, ex);
        }
    }

    private async Task SendLineAsync(string line, CancellationToken cancellationToken)
    {
        if (disposed || !hasConnectedClient)
        {
            return;
        }

        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (activeWriter is null)
            {
                return;
            }

            await activeWriter.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            LogPipeWriteError(logger, ex);
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task ClearActiveWriterAsync()
    {
        hasConnectedClient = false;
        if (disposed)
        {
            return;
        }

        await writeGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            activeWriter = null;
        }
        finally
        {
            writeGate.Release();
        }
    }

    private static async Task<string?> ReadBoundedLineAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        var buffer = new char[256];
        var exceeded = false;

        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return sb.Length > 0 ? (exceeded ? string.Empty : sb.ToString()) : null;
            }

            var ch = buffer[0];
            if (ch == '\n')
            {
                return exceeded ? new string('X', ShellIpcCodec.MaxLineBytes + 1) : sb.ToString().TrimEnd('\r');
            }

            if (!exceeded)
            {
                if (sb.Length > ShellIpcCodec.MaxLineBytes)
                {
                    exceeded = true;
                }
                else
                {
                    sb.Append(ch);
                }
            }
        }
    }

    private NamedPipeServerStream CreateSecuredPipeServer(string pipeName)
    {
        if (OperatingSystem.IsWindows())
        {
            return CreateWindowsSecuredPipe(pipeName);
        }

        return new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
    }

    [SupportedOSPlatform("windows")]
    private NamedPipeServerStream CreateWindowsSecuredPipe(string pipeName)
    {
        var security = new PipeSecurity();

        // Always allow LocalSystem full control.
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        // Grant ReadWrite to configured kiosk user group; fall back to current interactive dev user if group does not exist.
        var kioskGroupName = string.IsNullOrWhiteSpace(options.KioskGroupName)
            ? "BillingKiosk"
            : options.KioskGroupName.Trim();

        var grantedKiosk = false;
        try
        {
            var kioskSid = (SecurityIdentifier)new NTAccount(kioskGroupName).Translate(typeof(SecurityIdentifier));
            security.AddAccessRule(new PipeAccessRule(
                kioskSid,
                PipeAccessRights.ReadWrite,
                AccessControlType.Allow));
            grantedKiosk = true;
        }
        catch (IdentityNotMappedException)
        {
            LogKioskGroupNotFoundFallback(logger, kioskGroupName);
        }

        if (!grantedKiosk)
        {
            using var currentIdentity = WindowsIdentity.GetCurrent();
            if (currentIdentity.User is not null)
            {
                security.AddAccessRule(new PipeAccessRule(
                    currentIdentity.User,
                    PipeAccessRights.FullControl,
                    AccessControlType.Allow));
            }
        }

        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 4096,
            outBufferSize: 4096,
            pipeSecurity: security);
    }

    [LoggerMessage(EventId = 9070, Level = LogLevel.Information, Message = "Shell IPC Named Pipe server listening on pipe '{PipeName}'.")]
    private static partial void LogIpcListening(ILogger logger, string pipeName);

    [LoggerMessage(EventId = 9071, Level = LogLevel.Information, Message = "Shell client connected to Named Pipe {PipeName}.")]
    private static partial void LogShellConnected(ILogger logger, string pipeName);

    [LoggerMessage(EventId = 9072, Level = LogLevel.Warning, Message = "Rejected malformed or oversized IPC message (length={Length}).")]
    private static partial void LogInvalidIpcMessage(ILogger logger, int length);

    [LoggerMessage(EventId = 9073, Level = LogLevel.Warning, Message = "Error dispatching incoming Shell IPC message {MessageType}.")]
    private static partial void LogIncomingDispatchError(ILogger logger, string messageType, Exception exception);

    [LoggerMessage(EventId = 9074, Level = LogLevel.Warning, Message = "Named pipe server loop error on {PipeName}; recycling pipe instance.")]
    private static partial void LogPipeLoopError(ILogger logger, string pipeName, Exception exception);

    [LoggerMessage(EventId = 9075, Level = LogLevel.Debug, Message = "Error writing IPC message to Shell pipe.")]
    private static partial void LogPipeWriteError(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 9076, Level = LogLevel.Warning, Message = "Kiosk user group '{GroupName}' was not found; falling back to current Windows user for dev Named Pipe ACL.")]
    private static partial void LogKioskGroupNotFoundFallback(ILogger logger, string groupName);
}
