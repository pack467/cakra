using System.Text;
using System.Text.Json;
using Shared.Protocol;

namespace Client.Service.Commands;

/// <summary>
/// Persists the last N (default 200) executed CommandIds and their CommandAck outcomes on disk
/// so retried commands from the server are never executed twice even across service restarts.
/// </summary>
public sealed class CommandDeduplicationStore : IDisposable
{
    public const int DefaultMaxEntries = 200;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string cacheFilePath;
    private readonly int maxEntries;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly LinkedList<CommandAck> order = new();
    private readonly Dictionary<Guid, LinkedListNode<CommandAck>> index = new();

    public CommandDeduplicationStore(string cacheFilePath, int maxEntries = DefaultMaxEntries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheFilePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);

        this.cacheFilePath = cacheFilePath;
        this.maxEntries = maxEntries;
        LoadFromDiskSync();
    }

    public int Count
    {
        get
        {
            gate.Wait();
            try
            {
                return index.Count;
            }
            finally
            {
                gate.Release();
            }
        }
    }

    public bool TryGet(Guid commandId, out CommandAck ack)
    {
        gate.Wait();
        try
        {
            if (index.TryGetValue(commandId, out var node))
            {
                ack = node.Value;
                return true;
            }

            ack = default!;
            return false;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RecordAsync(CommandAck ack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ack);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (index.TryGetValue(ack.CommandId, out var existing))
            {
                existing.Value = ack;
            }
            else
            {
                var node = order.AddLast(ack);
                index[ack.CommandId] = node;

                while (order.Count > maxEntries && order.First is { } oldest)
                {
                    order.RemoveFirst();
                    index.Remove(oldest.Value.CommandId);
                }
            }

            await PersistAtomicallyAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();

    private void LoadFromDiskSync()
    {
        if (!File.Exists(cacheFilePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(cacheFilePath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<List<CommandAck>>(json, JsonOptions);
            if (loaded is null)
            {
                return;
            }

            foreach (var ack in loaded)
            {
                if (ack.CommandId == Guid.Empty || index.ContainsKey(ack.CommandId))
                {
                    continue;
                }

                var node = order.AddLast(ack);
                index[ack.CommandId] = node;

                while (order.Count > maxEntries && order.First is { } oldest)
                {
                    order.RemoveFirst();
                    index.Remove(oldest.Value.CommandId);
                }
            }
        }
        catch (JsonException)
        {
            // Corrupted cache file is safely ignored and overwritten on next command.
        }
    }

    private async Task PersistAtomicallyAsync(CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(cacheFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var snapshot = order.ToList();
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        var tempPath = $"{cacheFilePath}.{Guid.NewGuid():N}.tmp";

        await File.WriteAllTextAsync(tempPath, json, Utf8NoBom, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, cacheFilePath, overwrite: true);
    }
}
