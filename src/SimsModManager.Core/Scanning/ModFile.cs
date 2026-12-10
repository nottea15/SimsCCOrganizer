using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scripts;

namespace SimsModManager.Core.Scanning;

/// <summary>Placement and integrity problems found during a scan. The Problems screen groups by these.</summary>
[Flags]
public enum FileProblems
{
    None = 0,
    ScriptTooDeep = 1 << 0,
    PackageTooDeep = 1 << 1,
    TrayFileInMods = 1 << 2,
    UnextractedArchive = 1 << 3,
    Corrupt = 1 << 4,
    EmptyFile = 1 << 5,

    /// <summary>
    /// Couldn't be opened (locked by another program, access denied). Not the same as Corrupt: the file may
    /// be perfectly fine, so it must never be offered for clean-up. A rescan usually clears it.
    /// </summary>
    Unreadable = 1 << 6,
}

/// <summary>
/// One scanned file. Immutable: a rescan produces new instances.
/// <c>RelativePath</c> is relative to the Mods folder. <c>Depth</c> counts folders between Mods and the
/// file: Mods\a.package = 0, Mods\X\a.package = 1. A <c>Disabled</c> file is in Mods_Disabled, and its path and
/// depth are relative to that folder instead. <c>Zone</c> is the file's Zone.Identifier (download source), if any.
/// </summary>
public sealed record ModFile(
    string FullPath,
    string RelativePath,
    long SizeBytes,
    DateTime LastWriteUtc,
    FileKind Kind,
    int Depth,
    string? ContentHash,
    FileClassification Classification,
    FileProblems Problems,
    PackageSummary? Package,
    ScriptSummary? Script,
    string? Error,
    bool Disabled = false,
    ZoneInfo? Zone = null);
