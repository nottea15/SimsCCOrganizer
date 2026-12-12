using SimsModManager.Core.Game;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// What the planner and validator may ask the disk, for root-relative paths: is there a file, is there a folder, and
/// which folders under Mods hold no file at any depth (<see cref="EmptyFolders"/>, for "Remove unneeded files and
/// empty folders"). Tests answer from a pretend folder; the app from the real one.
/// </summary>
internal sealed record PlanDisk(Func<string, bool> FileExists, Func<string, bool> DirectoryExists, Func<IReadOnlyList<string>>? EmptyFolders = null)
{
    public static PlanDisk For(GamePaths paths) => new(
        p => File.Exists(Path.Combine(paths.Root, p)),
        p => Directory.Exists(Path.Combine(paths.Root, p)),
        () => EmptyFoldersUnder(paths));

    /// <summary>The folders under Mods ("Mods\old\empty") with no file inside, however deep. Only reads the disk.</summary>
    internal static IReadOnlyList<string> EmptyFoldersUnder(GamePaths paths)
    {
        if (!Directory.Exists(paths.Mods))
        {
            return [];
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(paths.Mods, "*", options))
        {
            // A file keeps its folder and every folder above it.
            for (var folder = Path.GetDirectoryName(file); folder is not null && folder.Length > paths.Mods.Length && occupied.Add(folder);
                folder = Path.GetDirectoryName(folder))
            {
            }
        }

        // Linked folders (mklink /J to another drive) are skipped, and so is everything inside them: removing one would
        // remove the link, and Undo can only bring back a plain folder.
        var notLinked = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return [.. Directory.EnumerateDirectories(paths.Mods, "*", notLinked)
            .Where(d => !occupied.Contains(d) && SurelyEmpty(d))
            .Select(d => Path.GetRelativePath(paths.Root, d))];
    }

    // The pass above skips folders it can't read, which would make them look empty: check each one strictly.
    private static bool SurelyEmpty(string folder)
    {
        try
        {
            return !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
