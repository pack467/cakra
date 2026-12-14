using System.IO;
using System.IO.Pipes;
using System.Text;

namespace Client.Shell.Ipc;

public interface IShellPipeClient : IDisposable
{
    bool IsConnected { get; }

    event Action<bool>? ConnectionChanged;

    event Action<PipeStateChangedPayload>? StateChangedReceived;

    event Action<PipeTimerUpdatePayload>? TimerUpdateReceived;

    event Action<PipeShowMessagePayload>? ShowMessageReceived;

    Task RunAsync(CancellationToken stoppingToken);

    Task<bool> SendLoginRequestAsync(string username, string pin, CancellationToken cancellationToken = default);

    Task<bool> SendLogoutRequestAsync(CancellationToken cancellationToken = default);

    Task<bool> SendCallOperatorAsync(string? message, CancellationToken cancellationToken = default);
}

public sealed class ShellPipeClient : IShellPipeClient
{
    private static readonly TimeSpan[] ReconnectSchedule =
    [
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
    ];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string pipeName;
    private readonly TimeProvider timeProvider;
    private readonly Action<string>? log;
    private readonly SemaphoreSlim writeGate = new(1, 1);

    private StreamWriter? activeWriter;
    private volatile bool isConnected;
    private volatile bool isWaitingToReconnect;
    private bool disposed;

    public ShellPipeClient(
        string pipeName,
        TimeProvider timeProvider,
        Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.pipeName = pipeName.Trim();
        this.timeProvider = timeProvider;
        this.log = log;
    }

    public bool IsConnected => isConnected;

    public bool IsWaitingToReconnect => isWaitingToReconnect;

    public event Action<bool>? ConnectionChanged;

    public event Action<PipeStateChangedPayload>? StateChangedReceived;

    public event Action<PipeTimerUpdatePayload>? TimerUpdateReceived;

    public event Action<PipeShowMessagePayload>? ShowMessageReceived;

    public static TimeSpan GetReconnectDelay(int attempt)
    {
        if (attempt <= 0)
        {
            return ReconnectSchedule[0];
        }

        var idx = Math.Min(attempt, ReconnectSchedule.Length - 1);
        return ReconnectSchedule[idx];
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var failedAttempts = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeClientStream? pipe = null;
            try
            {
                pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(timeout: 2_000, stoppingToken).ConfigureAwait(false);

                failedAttempts = 0;
                log?.Invoke($"Connected to Named Pipe '{pipeName}'.");

                await ReadLoopAsync(pipe, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                log?.Invoke($"Named Pipe '{pipeName}' unavailable ({ex.Message}).");
            }
            finally
            {
                await ClearConnectionAsync().ConfigureAwait(false);
                if (pipe is not null)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            var delay = GetReconnectDelay(failedAttempts++);
            log?.Invoke($"Reconnecting to Named Pipe '{pipeName}' in {delay.TotalMilliseconds:F0}ms...");
            await WaitDelayAsync(delay, stoppingToken).ConfigureAwait(false);
        }
    }

    public Task<bool> SendLoginRequestAsync(string username, string pin, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(pin);
        var line = ShellPipeCodec.SerializeLoginRequest(new PipeLoginRequestPayload(username.Trim(), pin));
        return SendLineAsync(line, cancellationToken);
    }

    public Task<bool> SendLogoutRequestAsync(CancellationToken cancellationToken = default) =>
        SendLineAsync(ShellPipeCodec.SerializeLogoutRequest(), cancellationToken);

    public Task<bool> SendCallOperatorAsync(string? message, CancellationToken cancellationToken = default) =>
        SendLineAsync(ShellPipeCodec.SerializeCallOperator(new PipeCallOperatorPayload(message)), cancellationToken);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        writeGate.Dispose();
    }

    private async Task ReadLoopAsync(NamedPipeClientStream pipe, CancellationToken stoppingToken)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, Utf8NoBom, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };

        await writeGate.WaitAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            activeWriter = writer;
            isConnected = true;
        }
        finally
        {
            writeGate.Release();
        }

        ConnectionChanged?.Invoke(true);

        while (pipe.IsConnected && !stoppingToken.IsCancellationRequested)
        {
            var line = await ReadBoundedLineAsync(reader, stoppingToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!ShellPipeCodec.TryParse(line, out var envelope) || envelope is null)
            {
                log?.Invoke($"Ignored invalid/oversized pipe line (len={line.Length}).");
                continue;
            }

            DispatchEnvelope(envelope);
        }
    }

    private void DispatchEnvelope(ShellPipeEnvelope envelope)
    {
        try
        {
            switch (envelope.Type)
            {
                case ShellPipeMessageTypes.StateChanged:
                    if (envelope.DeserializePayload<PipeStateChangedPayload>() is { } statePayload)
                    {
                        StateChangedReceived?.Invoke(statePayload);
                    }

                    break;

                case ShellPipeMessageTypes.TimerUpdate:
                    if (envelope.DeserializePayload<PipeTimerUpdatePayload>() is { } timerPayload)
                    {
                        TimerUpdateReceived?.Invoke(timerPayload);
                    }

                    break;

                case ShellPipeMessageTypes.ShowMessage:
                    if (envelope.DeserializePayload<PipeShowMessagePayload>() is { } msgPayload)
                    {
                        ShowMessageReceived?.Invoke(msgPayload);
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"Error dispatching pipe message '{envelope.Type}': {ex.Message}");
        }
    }

    private async Task<bool> SendLineAsync(string line, CancellationToken cancellationToken)
    {
        if (disposed || !isConnected)
        {
            return false;
        }

        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (activeWriter is null || !isConnected)
            {
                return false;
            }

            await activeWriter.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (IOException ex)
        {
            log?.Invoke($"Named Pipe write failed: {ex.Message}");
            return false;
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task ClearConnectionAsync()
    {
        var wasConnected = isConnected;
        isConnected = false;

        if (!disposed)
        {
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

        if (wasConnected)
        {
            log?.Invoke($"Disconnected from Named Pipe '{pipeName}'.");
            ConnectionChanged?.Invoke(false);
        }
    }

    private async Task WaitDelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var reg = cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), tcs);
        await using var timer = timeProvider.CreateTimer(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            tcs,
            dueTime: delay,
            period: Timeout.InfiniteTimeSpan);

        isWaitingToReconnect = true;
        try
        {
            await tcs.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Graceful stop.
        }
        finally
        {
            isWaitingToReconnect = false;
        }
    }

    private static async Task<string?> ReadBoundedLineAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        var buffer = new char[1];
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
                return exceeded ? new string('X', ShellPipeCodec.MaxLineBytes + 1) : sb.ToString().TrimEnd('\r');
            }

            if (!exceeded)
            {
                if (sb.Length > ShellPipeCodec.MaxLineBytes)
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
}
