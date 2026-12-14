using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Client.Service.Queue;

[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Domain type name specified by blueprint and Prompt 09 (EventQueue).")]
public interface IEventQueue
{
    int Count { get; }

    Task EnqueueAsync(QueuedEvent item, CancellationToken cancellationToken = default);

    Task<int> FlushAsync(
        Func<QueuedEvent, CancellationToken, Task<bool>> sender,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<QueuedEvent>> SnapshotAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Crash-safe persistent FIFO JSON Lines queue stored under %ProgramData%\Billing\queue\events.jsonl.
/// Appends flush to disk; compaction/eviction/trimming uses atomic temp-file replacement;
/// truncated/corrupt lines after power loss are skipped with a warning without losing surviving entries.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Domain type name specified by blueprint and Prompt 09 (EventQueue).")]
public sealed partial class PersistentEventQueue : IEventQueue, IDisposable
{
    public const int DefaultMaxEntries = 10_000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string queueDirectory;
    private readonly string queueFilePath;
    private readonly int maxEntries;
    private readonly ILogger<PersistentEventQueue> logger;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<QueuedEvent> items = [];

    public PersistentEventQueue(
        string queueDirectory,
        int maxEntries,
        ILogger<PersistentEventQueue> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueDirectory);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);

        this.queueDirectory = queueDirectory;
        queueFilePath = Path.Combine(queueDirectory, "events.jsonl");
        this.maxEntries = maxEntries;
        this.logger = logger;

        LoadFromDiskSync();
    }

    public string QueueFilePath => queueFilePath;

    public int Count
    {
        get
        {
            gate.Wait();
            try
            {
                return items.Count;
            }
            finally
            {
                gate.Release();
            }
        }
    }

    public async Task EnqueueAsync(QueuedEvent item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(queueDirectory);

            if (items.Count >= maxEntries)
            {
                var overflow = (items.Count - maxEntries) + 1;
                items.RemoveRange(0, overflow);
                items.Add(item);
                LogQueueOverflowEvicted(logger, overflow, maxEntries);
                await RewriteAtomicallyAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                items.Add(item);
                await AppendLineDurableAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<int> FlushAsync(
        Func<QueuedEvent, CancellationToken, Task<bool>> sender,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (items.Count == 0)
            {
                return 0;
            }

            var sentCount = 0;
            for (var i = 0; i < items.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                bool delivered;
                try
                {
                    delivered = await sender(items[i], cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogFlushItemError(logger, items[i].Id, items[i].Kind, ex);
                    break;
                }

                if (!delivered)
                {
                    break;
                }

                sentCount++;
            }

            if (sentCount > 0)
            {
                items.RemoveRange(0, sentCount);
                await RewriteAtomicallyAsync(CancellationToken.None).ConfigureAwait(false);
                LogQueueFlushed(logger, sentCount, items.Count);
            }

            return sentCount;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<QueuedEvent>> SnapshotAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return items.ToArray();
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();

    private void LoadFromDiskSync()
    {
        if (!File.Exists(queueFilePath))
        {
            return;
        }

        var skippedLines = 0;
        var lineNumber = 0;
        foreach (var rawLine in File.ReadLines(queueFilePath, Encoding.UTF8))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<QueuedEvent>(rawLine, JsonOptions);
                if (parsed is not null && parsed.Id != Guid.Empty)
                {
                    items.Add(parsed);
                }
                else
                {
                    skippedLines++;
                }
            }
            catch (JsonException)
            {
                skippedLines++;
                LogCorruptQueueLineSkipped(logger, lineNumber, queueFilePath);
            }
        }

        if (items.Count > maxEntries)
        {
            var excess = items.Count - maxEntries;
            items.RemoveRange(0, excess);
            skippedLines += excess;
        }

        if (skippedLines > 0)
        {
            RewriteAtomicallySync();
        }
    }

    private async Task AppendLineDurableAsync(QueuedEvent item, CancellationToken cancellationToken)
    {
        var line = JsonSerializer.Serialize(item, JsonOptions) + "\n";
        var bytes = Utf8NoBom.GetBytes(line);

        await using var stream = new FileStream(
            queueFilePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);

        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private async Task RewriteAtomicallyAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(queueDirectory);
        var tempPath = $"{queueFilePath}.{Guid.NewGuid():N}.tmp";

        await using (var stream = new FileStream(
            tempPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true))
        {
            foreach (var entry in items)
            {
                var bytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(entry, JsonOptions) + "\n");
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            }

            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, queueFilePath, overwrite: true);
    }

    private void RewriteAtomicallySync()
    {
        Directory.CreateDirectory(queueDirectory);
        var tempPath = $"{queueFilePath}.{Guid.NewGuid():N}.tmp";

        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            foreach (var entry in items)
            {
                var bytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(entry, JsonOptions) + "\n");
                stream.Write(bytes);
            }

            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, queueFilePath, overwrite: true);
    }

    [LoggerMessage(EventId = 9040, Level = LogLevel.Warning, Message = "EventQueue reached capacity ({MaxEntries}); evicted {EvictedCount} oldest item(s).")]
    private static partial void LogQueueOverflowEvicted(ILogger logger, int evictedCount, int maxEntries);

    [LoggerMessage(EventId = 9041, Level = LogLevel.Warning, Message = "Skipped corrupt JSON line {LineNumber} while loading persistent event queue {Path}.")]
    private static partial void LogCorruptQueueLineSkipped(ILogger logger, int lineNumber, string path);

    [LoggerMessage(EventId = 9042, Level = LogLevel.Warning, Message = "Error flushing queued event {EventId} ({Kind}); pausing flush.")]
    private static partial void LogFlushItemError(ILogger logger, Guid eventId, QueuedEventKind kind, Exception exception);

    [LoggerMessage(EventId = 9043, Level = LogLevel.Information, Message = "Flushed {SentCount} queued event(s) to server ({RemainingCount} remaining).")]
    private static partial void LogQueueFlushed(ILogger logger, int sentCount, int remainingCount);
}
