using SimsModManager.Core.Game;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Scanning;

/// <summary>Live progress for the UI/CLI. Reported periodically, not per file.</summary>
public sealed record ScanProgress(int FilesFound, int FilesInspected, string? CurrentPath, bool EnumerationComplete);

/// <summary>Files with identical content (same hash and size).</summary>
public sealed record DuplicateGroup(string ContentHash, long SizeBytes, IReadOnlyList<ModFile> Files);

/// <summary>A resource key present in more than one distinct package: only one version wins in-game.</summary>
public sealed record TgiConflict(Tgi Key, IReadOnlyList<ModFile> Files);

public sealed record ScanOptions
{
    /// <summary>Parallel inspectors. Default: one per CPU core.</summary>
    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;

    public bool ComputeHashes { get; init; } = true;

    /// <summary>How often (in inspected files) progress is reported.</summary>
    public int ProgressInterval { get; init; } = 25;

    /// <summary>
    /// Optional filter for incremental scans: called with each file and where it is; return false to skip
    /// inspecting it (it's listed in <see cref="ScanResult.SkippedPaths"/> instead). Called concurrently.
    /// </summary>
    public Func<FileInfo, ModPath, bool>? ShouldInspect { get; init; }
}

/// <summary>Where a scanned file is: its path relative to Mods, or to Mods_Disabled when <paramref name="Disabled"/>.</summary>
public readonly record struct ModPath(string RelativePath, bool Disabled);

/// <summary>
/// The outcome of a scan. <see cref="Duplicates"/> and <see cref="Conflicts"/> only consider inspected
/// <see cref="Files"/>; after an incremental scan, query the index for library-wide results.
/// </summary>
public sealed record ScanResult(
    GamePaths Paths,
    int MaxPackageDepth,
    IReadOnlyList<ModFile> Files,
    IReadOnlyList<DuplicateGroup> Duplicates,
    IReadOnlyList<TgiConflict> Conflicts,
    TimeSpan Elapsed,
    IReadOnlyList<ModPath> SkippedPaths);
