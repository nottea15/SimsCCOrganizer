using SimsModManager.Core.Game;

namespace SimsModManager.Core.Locking;

/// <summary>
/// What the user locked in one library: folders (paths under Mods) and single files (index ids). A locked folder
/// locks everything inside it, subfolders included, and files added to it later. Organize never moves a locked file
/// and never removes a locked folder; everything else (disable, delete, merge) still works on locked files.
/// </summary>
public sealed class LockSet
{
    private readonly string[] _folders;

    public LockSet(IEnumerable<string> folders, IEnumerable<long> fileIds)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(fileIds);

        // Shortest first, so the first match is the outermost locked folder: "locked with its folder" names the one
        // the user would unlock to free the file.
        _folders = [.. folders.Select(Normalize).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)];
        FileIds = fileIds.ToHashSet();
    }

    public static LockSet Empty { get; } = new([], []);

    /// <summary>Locked folders under Mods ("My Hair Collection"), outermost first.</summary>
    public IReadOnlyList<string> Folders => _folders;

    /// <summary>Files locked on their own (not just because of their folder).</summary>
    public IReadOnlySet<long> FileIds { get; }

    public bool IsEmpty => _folders.Length == 0 && FileIds.Count == 0;

    /// <summary>
    /// The locked folder that <paramref name="folder"/> is, or is inside of (outermost first), or null. "" is Mods
    /// itself, which can't be locked.
    /// </summary>
    public string? FolderLocking(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var normalized = Normalize(folder);
        if (normalized.Length == 0)
        {
            return null;
        }

        foreach (var locked in _folders)
        {
            if (normalized.Length == locked.Length
                ? string.Equals(normalized, locked, StringComparison.OrdinalIgnoreCase)
                : normalized.Length > locked.Length && normalized[locked.Length] == Path.DirectorySeparatorChar
                  && normalized.StartsWith(locked, StringComparison.OrdinalIgnoreCase))
            {
                return locked;
            }
        }

        return null;
    }

    /// <summary>The locked folder that holds the file at <paramref name="relativePath"/> (under Mods or Mods_Disabled), or null.</summary>
    public string? FolderHolding(string relativePath) =>
        FolderLocking(Path.GetDirectoryName(Normalize(relativePath)) ?? "");

    public bool IsLocked(long fileId, string relativePath) => FileIds.Contains(fileId) || FolderHolding(relativePath) is not null;

    /// <summary>Locked folders that aren't on disk any more (moved or deleted outside the app): in neither Mods nor Mods_Disabled.</summary>
    public IReadOnlyList<string> MissingFolders(GamePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return [.. _folders.Where(f => !Directory.Exists(Path.Combine(paths.Mods, f)) && !Directory.Exists(Path.Combine(paths.ModsDisabled, f)))];
    }

    /// <summary>"a/b\" → "a\b": one separator, none at the ends.</summary>
    internal static string Normalize(string path) =>
        path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar, ' ');
}
