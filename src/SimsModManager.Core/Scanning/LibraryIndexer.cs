using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;

namespace SimsModManager.Core.Scanning;

/// <summary>Summary of one incremental scan.</summary>
public sealed record IndexResult(
    LibraryInfo Library,
    int Inspected,
    int Unchanged,
    int Removed,
    bool FullRescan,
    TimeSpan Elapsed,
    ScanResult Scan);

/// <summary>
/// Scans a Mods folder into the index, re-inspecting only what changed since the last scan:
/// enumerate → skip files whose (size, last-write time) match the index → inspect the rest → save in
/// batches → soft-remove files that disappeared. Covers Mods and Mods_Disabled; read-only towards both.
/// </summary>
public sealed partial class LibraryIndexer(LibraryRepository libraries, FileRepository files, ILogger<LibraryIndexer>? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<LibraryIndexer>.Instance;

    /// <summary>
    /// Bump whenever inspection or classification logic changes what gets stored: every library's next
    /// scan then re-inspects all files instead of trusting results computed by the old code.
    /// </summary>
    public const int IndexVersion = 2; // 2: Zone.Identifier (download source) stored for creator detection

    public async Task<IndexResult> IndexAsync(
        GamePaths paths,
        ScanOptions? options = null,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new ScanOptions();
        var stopwatch = Stopwatch.StartNew();

        // Everything this scan touches gets last_seen = scanUtc; whatever keeps an older value afterwards is gone.
        var scanUtc = DateTime.UtcNow;

        var library = await libraries.GetOrCreateAsync(paths.Root, ct).ConfigureAwait(false);
        var maxPackageDepth = await ResourceCfg.ReadMaxPackageDepthAsync(paths, ct).ConfigureAwait(false);

        // Stored problems (e.g. "package too deep") depend on Resource.cfg, and classifications on our own code.
        // If either changed, nothing stored can be trusted.
        var fullRescan = library.IndexVersion != IndexVersion || library.MaxPackageDepth != maxPackageDepth;
        var known = fullRescan ? [] : await files.GetKnownAsync(library.Id, ct).ConfigureAwait(false);

        var scanOptions = options with
        {
            ShouldInspect = (file, where) =>
                !known.TryGetValue(FileKey.Of(where), out var previous) || HasChanged(previous, file, options.ComputeHashes),
        };

        var scan = await ModScanner.ScanAsync(paths, scanOptions, progress, ct).ConfigureAwait(false);

        // Only after a complete scan: a cancelled scan writes nothing, so it can't wrongly mark files as removed.
        await files.SaveInspectedAsync(library.Id, scan.Files, scanUtc, ct).ConfigureAwait(false);
        await files.TouchAsync(library.Id, scan.SkippedPaths, scanUtc, ct).ConfigureAwait(false);
        var removed = await files.MarkMissingAsRemovedAsync(library.Id, scanUtc, ct).ConfigureAwait(false);

        // The scanner reads Resource.cfg again. If the two reads disagree (edited mid-scan, or locked during one
        // read), the stored "too deep" flags mix two depths: record "unknown" so the next scan starts over.
        var recordedDepth = scan.MaxPackageDepth == maxPackageDepth ? maxPackageDepth : -1;
        await libraries.RecordScanAsync(library.Id, recordedDepth, IndexVersion, scanUtc, ct).ConfigureAwait(false);

        var updated = library with { MaxPackageDepth = recordedDepth, IndexVersion = IndexVersion, LastScanUtc = scanUtc };
        var result = new IndexResult(updated, scan.Files.Count, scan.SkippedPaths.Count, removed, fullRescan, stopwatch.Elapsed, scan);
        LogIndexed(_logger, paths.Root, result.Inspected, result.Unchanged, result.Removed, fullRescan, (long)result.Elapsed.TotalMilliseconds);
        return result;
    }

    // [LoggerMessage]: a source generator writes the method body. The message is parsed once at compile time
    // instead of on every call, and the values stay structured (searchable) instead of being formatted into text.
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Indexed {Root}: {Inspected} inspected, {Unchanged} unchanged, {Removed} removed, full rescan {FullRescan}, {ElapsedMs} ms")]
    private static partial void LogIndexed(ILogger logger, string root, int inspected, int unchanged, int removed, bool fullRescan, long elapsedMs);

    /// <summary>
    /// A file is re-inspected when its size or timestamp changed, when it couldn't be read last time (a lock is
    /// temporary), or when it has no hash yet but this scan computes hashes.
    /// </summary>
    internal static bool HasChanged(KnownFile previous, FileInfo current, bool computeHashes) =>
        previous.SizeBytes != current.Length
        || previous.LastWriteUtc.Ticks != current.LastWriteTimeUtc.Ticks
        || previous.Problems.HasFlag(FileProblems.Unreadable)
        || (computeHashes && previous.ContentHash is null && current.Length > 0);
}
