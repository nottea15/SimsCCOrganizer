using SimsModManager.Core.Data;
using SimsModManager.Core.Game;

namespace SimsModManager.Core.Operations;

/// <summary>
/// Builds the plans for disable, enable, trash, undo and clearing the thumbnail cache. Planning decides everything,
/// including the final name of every file, so execution never has to choose (a name picked at execution time
/// could be lost in a crash). It only reads the disk, to avoid names that are taken.
/// </summary>
public static class OperationPlanner
{
    /// <summary>Moves enabled files into Mods_Disabled, at the same relative path.</summary>
    public static OperationPlan Disable(GamePaths paths, IEnumerable<IndexedFile> files) =>
        Mirror(paths, [.. files.Where(f => !f.Disabled)], OperationKind.Disable, "Disabled");

    /// <summary>Moves disabled files back into Mods, at the same relative path.</summary>
    public static OperationPlan Enable(GamePaths paths, IEnumerable<IndexedFile> files) =>
        Mirror(paths, [.. files.Where(f => f.Disabled)], OperationKind.Enable, "Enabled");

    /// <summary>Moves files (enabled or disabled) into the app's trash, from where Undo brings them back.</summary>
    public static OperationPlan Trash(IEnumerable<IndexedFile> files)
    {
        var list = files.ToList();
        var steps = list.Select(f => new PlannedStep(StepAction.Trash, GamePaths.RootRelative(f.RelativePath, f.Disabled))).ToList();
        return new OperationPlan(OperationKind.Trash, Describe("Moved", list, " to the trash"), steps);
    }

    /// <summary>The game rebuilds localthumbcache.package on its next start; a stale one shows old or missing thumbnails
    /// after mods change. Null when there's no cache to clear.</summary>
    public static OperationPlan? ClearThumbnailCache(GamePaths paths) =>
        File.Exists(paths.LocalThumbCache)
            ? new OperationPlan(OperationKind.ClearThumbnailCache, "Cleared the game's thumbnail cache",
                [new PlannedStep(StepAction.Trash, Path.GetFileName(paths.LocalThumbCache))])
            : null;

    /// <summary>
    /// The inverse of a finished batch: the inverses of its done steps in reverse order. Folders a returning file
    /// needs that have disappeared since are created first (as steps, so undoing the undo would remove them again).
    /// </summary>
    public static OperationPlan Undo(GamePaths paths, OperationRecord record, IReadOnlyList<JournalStep> steps)
    {
        var inverses = steps.Where(s => s.Status == StepStatus.Done).OrderByDescending(s => s.Seq).Select(s => s.Inverse()).ToList();
        var folders = new Folders(paths);
        foreach (var step in inverses.Where(s => s.Action == StepAction.Move && s.Target is not null && !Path.IsPathRooted(s.Target)))
        {
            folders.Ensure(Path.GetDirectoryName(step.Target));
        }

        // An inverse may create one of these folders again later (the undo of a DeleteDirectoryIfEmpty); it then
        // finds it there and is Skipped, which is harmless.
        return new OperationPlan(OperationKind.Undo, $"Undo: {record.Description}", [.. folders.Steps, .. inverses], UndoOf: record.Id);
    }

    private static OperationPlan Mirror(GamePaths paths, IReadOnlyList<IndexedFile> files, OperationKind kind, string verb)
    {
        var toDisabled = kind == OperationKind.Disable;
        var folders = new Folders(paths);
        var moves = new List<PlannedStep>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var source = GamePaths.RootRelative(file.RelativePath, file.Disabled);
            var target = FreeName(paths, GamePaths.RootRelative(file.RelativePath, toDisabled), taken);
            folders.Ensure(Path.GetDirectoryName(target));
            moves.Add(new PlannedStep(StepAction.Move, source, target));

            // Only the app's own mirror folder is tidied up: empty folders the user made in Mods are theirs to keep.
            if (!toDisabled)
            {
                for (var dir = Path.GetDirectoryName(source); dir is not null && dir.Contains(Path.DirectorySeparatorChar); dir = Path.GetDirectoryName(dir))
                {
                    emptied.Add(dir);
                }
            }
        }

        // Deepest first, so a parent is only checked after its children had their chance to go.
        var cleanup = emptied
            .OrderByDescending(d => d.Count(c => c == Path.DirectorySeparatorChar))
            .Select(d => new PlannedStep(StepAction.DeleteDirectoryIfEmpty, d));

        return new OperationPlan(kind, Describe(verb, files, ""), [.. folders.Steps, .. moves, .. cleanup]);
    }

    /// <summary>
    /// <paramref name="wanted"/>, or "name (2).ext", "name (3).ext", … if that's taken on disk or earlier in this plan.
    /// </summary>
    internal static string FreeName(GamePaths paths, string wanted, HashSet<string> taken)
    {
        var folder = Path.GetDirectoryName(wanted) ?? "";
        var name = Path.GetFileNameWithoutExtension(wanted);
        var extension = Path.GetExtension(wanted);
        var candidate = wanted;
        for (var n = 2; taken.Contains(candidate) || Exists(paths, candidate); n++)
        {
            candidate = Path.Combine(folder, $"{name} ({n}){extension}");
        }

        taken.Add(candidate);
        return candidate;
    }

    private static bool Exists(GamePaths paths, string rootRelative)
    {
        var full = Path.Combine(paths.Root, rootRelative);
        return File.Exists(full) || Directory.Exists(full);
    }

    private static string Describe(string verb, IReadOnlyList<IndexedFile> files, string suffix) => files.Count switch
    {
        1 => $"{verb} {Path.GetFileName(files[0].RelativePath)}{suffix}",
        _ => $"{verb} {files.Count:N0} items{suffix}",
    };

    /// <summary>CreateDirectory steps for folders that don't exist yet, parents before children, each once.</summary>
    private sealed class Folders(GamePaths paths)
    {
        private readonly HashSet<string> _planned = new(StringComparer.OrdinalIgnoreCase);

        public List<PlannedStep> Steps { get; } = [];

        public void Ensure(string? folder)
        {
            if (string.IsNullOrEmpty(folder) || _planned.Contains(folder) || Directory.Exists(Path.Combine(paths.Root, folder)))
            {
                return;
            }

            Ensure(Path.GetDirectoryName(folder));
            _planned.Add(folder);
            Steps.Add(new PlannedStep(StepAction.CreateDirectory, folder));
        }
    }
}
