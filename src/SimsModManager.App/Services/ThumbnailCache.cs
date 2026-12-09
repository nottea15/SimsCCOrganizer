using Avalonia.Media.Imaging;
using Microsoft.Extensions.Logging;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Thumbnails;

namespace SimsModManager.App.Services;

/// <summary>
/// The in-memory layer over <see cref="ThumbnailStore"/>'s disk cache: decoded bitmaps, most recently used kept,
/// at most <see cref="Capacity"/> in all (more only while more than that are leased, i.e. on screen). A bitmap is
/// only disposed when it's evicted and no lease is open.
/// </summary>
/// <remarks>
/// Decoding at display width (<see cref="Bitmap.DecodeToWidth"/>) keeps memory small: a 160 px card costs ~100 KB
/// instead of the full thumbnail. Only a few packages are opened at once (<see cref="MaxParallelLoads"/>), so a
/// fast scroll doesn't hammer the disk; cards that scroll away cancel their pending loads.
/// </remarks>
public sealed partial class ThumbnailCache(ThumbnailStore store, ILogger<ThumbnailCache> logger) : IThumbnailCache, IDisposable
{
    public const int Capacity = 400;
    public const int MaxParallelLoads = 4;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = [];
    private readonly LinkedList<string> _recent = []; // most recently used first
    private readonly SemaphoreSlim _loads = new(MaxParallelLoads);
    private bool _disposed;

    /// <summary>How many unleased bitmaps to keep. Lowered by tests so eviction is cheap to reach.</summary>
    internal int MaxEntries { get; init; } = Capacity;

    /// <summary>Bitmaps currently held, leased or not. For tests.</summary>
    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public async Task<ThumbnailLease?> AcquireAsync(LibraryItem item, int width, CancellationToken ct)
    {
        if (!item.IsReadablePackage)
        {
            return null;
        }

        // The content hash identifies the image even after a move; without one, the row id is the best we have.
        var key = $"{item.File.ContentHash ?? "id" + item.File.Id}@{width}";
        if (TryLease(key) is { } cached)
        {
            return cached;
        }

        Bitmap? bitmap;
        await _loads.WaitAsync(ct);
        try
        {
            // Off the UI thread: opening the package and decoding are both blocking work.
            bitmap = await Task.Run(async () =>
            {
                var bytes = await store.GetAsync(item.FullPath, item.File.ContentHash, ct);
                return bytes is null ? null : Decode(bytes, width, item.FullPath);
            }, ct);
        }
        finally
        {
            _loads.Release();
        }

        if (bitmap is null)
        {
            return null;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                bitmap.Dispose();
                return null;
            }

            if (_entries.TryGetValue(key, out var raced))
            {
                // Another card loaded the same image meanwhile: keep theirs.
                bitmap.Dispose();
                return Lease(key, raced);
            }

            var entry = new Entry(bitmap, _recent.AddFirst(key));
            _entries.Add(key, entry);
            var lease = Lease(key, entry);
            EvictUnused();
            return lease;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var entry in _entries.Values)
            {
                entry.Bitmap.Dispose();
            }

            _entries.Clear();
            _recent.Clear();
        }
    }

    private ThumbnailLease? TryLease(string key)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(key, out var entry) ? Lease(key, entry) : null;
        }
    }

    // Callers hold _gate.
    private ThumbnailLease Lease(string key, Entry entry)
    {
        entry.Leases++;
        _recent.Remove(entry.Node);
        _recent.AddFirst(entry.Node);
        return new ThumbnailLease(entry.Bitmap, () => Release(key, entry));
    }

    private void Release(string key, Entry entry)
    {
        lock (_gate)
        {
            entry.Leases--;
            if (_entries.TryGetValue(key, out var current) && current == entry)
            {
                EvictUnused();
            }
        }
    }

    // Callers hold _gate. Oldest first; leased bitmaps are skipped, so the cache can briefly exceed its capacity
    // when more than MaxEntries thumbnails are on screen at once.
    private void EvictUnused()
    {
        var node = _recent.Last;
        while (_entries.Count > MaxEntries && node is not null)
        {
            var previous = node.Previous;
            var entry = _entries[node.Value];
            if (entry.Leases == 0)
            {
                _recent.Remove(node);
                _entries.Remove(node.Value);
                entry.Bitmap.Dispose();
            }

            node = previous;
        }
    }

    private Bitmap? Decode(byte[] bytes, int width, string path)
    {
        try
        {
            // Cache files were checked when extracted; checking again keeps a tampered cache file from costing gigabytes.
            if (!ImageFormat.TryGetSize(bytes, out var w, out var h) || w > PackageDetailsReader.MaxThumbnailSide || h > PackageDetailsReader.MaxThumbnailSide)
            {
                return null;
            }
            using var stream = new MemoryStream(bytes, writable: false);
            return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // An image Skia can't read: show the placeholder.
            LogDecodeFailed(logger, path, e.Message);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Couldn't decode the thumbnail of {Path}: {Reason}")]
    private static partial void LogDecodeFailed(ILogger logger, string path, string reason);

    private sealed class Entry(Bitmap bitmap, LinkedListNode<string> node)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public LinkedListNode<string> Node { get; } = node;
        public int Leases { get; set; }
    }
}
