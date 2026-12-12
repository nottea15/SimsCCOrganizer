using System.Globalization;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Files;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Builds the organize preview's two trees from a plan: "Before" is the library as it is, each file marked with
/// what happens to it; "After" is where every file ends up. Locked files and folders are marked in both, and the
/// Before tree's other rows can be locked from the preview. Pure, so it runs off the UI thread.
/// </summary>
internal static class PlanTree
{
    public static PlanTreeNode Before(IReadOnlyList<OrganizeItem> items, OrganizePlan plan, LockSet? locks = null, CategoryCatalog? categories = null)
    {
        locks ??= LockSet.Empty;
        var moves = plan.Moves.ToDictionary(m => m.From, StringComparer.OrdinalIgnoreCase);
        var trashed = plan.Trashed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var emptied = FoldersOf(plan, StepAction.DeleteDirectoryIfEmpty);
        var tree = new Builder("Mods", locks, offerLock: true);
        foreach (var item in items)
        {
            var path = Path.Combine("Mods", item.RelativePath);
            var node = tree.AddFile(path, IconOf(item.Kind));
            if (IsLocked(item, locks))
            {
                (node.State, node.Meta) = (TreeRowState.Locked, "locked");
                node.CanUnlock = locks.FolderHolding(item.RelativePath) is null; // a folder lock is undone on the folder's row
                continue;
            }

            node.CanLock = item.Kind != FileKind.Config;
            if (trashed.Contains(path))
            {
                (node.State, node.Meta) = (TreeRowState.Removed, "→ trash"); // "Remove unneeded files"
                continue;
            }

            if (moves.TryGetValue(path, out var move))
            {
                (node.State, node.Meta) = move switch
                {
                    { Renamed: true } => (TreeRowState.Conflict, "→ conflict"),
                    { Reason: MoveReason.Tray } => (TreeRowState.Moved, "→ Tray"),
                    { Reason: MoveReason.ScriptFolder } when Depth(item.RelativePath) > 1 => (TreeRowState.Moved, "→ too deep"),
                    _ => (TreeRowState.Moved, "→ moves"),
                };
            }
            else if (item.Kind == FileKind.Config)
            {
                node.Meta = "kept";
            }
        }

        foreach (var folder in emptied)
        {
            if (tree.Folder(folder) is { } node)
            {
                node.State = TreeRowState.Removed;
            }
        }

        return tree.Finish(folder => folder.State switch
        {
            TreeRowState.Removed => "emptied",
            TreeRowState.Locked => $"locked · {folder.FileCount:N0}",
            _ => OwnFolderMeta(folder, categories),
        });
    }

    /// <summary>Mods as it will be, and Tray when tray files go there (only those: Tray isn't in the library).</summary>
    public static IReadOnlyList<PlanTreeNode> After(IReadOnlyList<OrganizeItem> items, OrganizePlan plan, LockSet? locks = null, CategoryCatalog? categories = null)
    {
        locks ??= LockSet.Empty;
        var moves = plan.Moves.ToDictionary(m => m.From, StringComparer.OrdinalIgnoreCase);
        var trashed = plan.Trashed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var created = FoldersOf(plan, StepAction.CreateDirectory);
        var mods = new Builder("Mods", locks, offerLock: false);
        var tray = new Builder("Tray", LockSet.Empty, offerLock: false);
        foreach (var item in items)
        {
            var from = Path.Combine("Mods", item.RelativePath);
            if (trashed.Contains(from))
            {
                continue; // in the app's trash afterwards
            }

            if (!moves.TryGetValue(from, out var move))
            {
                var stays = mods.AddFile(from, IconOf(item.Kind));
                if (IsLocked(item, locks))
                {
                    (stays.State, stays.Meta) = (TreeRowState.Locked, "locked");
                }

                continue;
            }

            var node = (move.Reason == MoveReason.Tray ? tray : mods).AddFile(move.To, IconOf(item.Kind));
            (node.State, node.Meta) = move switch
            {
                { Renamed: true } => (TreeRowState.Conflict, "conflict"),
                { Reason: MoveReason.KeptWithScript } => (TreeRowState.Moved, "kept together"),
                _ => (TreeRowState.Moved, "moved"),
            };
        }

        foreach (var folder in created)
        {
            if ((mods.Folder(folder) ?? tray.Folder(folder)) is { } node)
            {
                node.IsNew = true;
            }
        }

        var trees = new List<PlanTreeNode> { mods.Finish(folder => folder.State == TreeRowState.Locked ? $"locked · {folder.FileCount:N0}" : OwnFolderMeta(folder, categories)) };
        if (tray.HasFiles)
        {
            trees.Add(tray.Finish(_ => null));
        }

        return trees;
    }

    /// <summary>Like Explorer: "_Unknown Creator" before letters, "v2" before "v10", case ignored.</summary>
    private static readonly StringComparer NameOrder =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    // "Hair folder" on the folder the user chose for Hair (Feature F), in both trees.
    private static string? OwnFolderMeta(PlanTreeNode folder, CategoryCatalog? categories)
    {
        if (categories is null || !categories.HasOwnFolders || folder.ModsPath is not { } path)
        {
            return null;
        }

        var labels = new CategoryLabels(categories);
        return categories.Keys.Where(k => string.Equals(categories.OwnFolderOf(k), path, StringComparison.OrdinalIgnoreCase))
            .Select(k => $"{labels.Of(k)} folder · {folder.FileCount:N0}").FirstOrDefault();
    }

    private static bool IsLocked(OrganizeItem item, LockSet locks) => item.Locked || locks.FolderHolding(item.RelativePath) is not null;

    private static HashSet<string> FoldersOf(OrganizePlan plan, StepAction action) =>
        plan.Operation.Steps.Where(s => s.Action == action).Select(s => s.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static int Depth(string relativePath) => relativePath.Count(c => c == Path.DirectorySeparatorChar);

    private static TreeIcon IconOf(FileKind kind) => kind switch
    {
        FileKind.Script => TreeIcon.Script,
        FileKind.TrayItem => TreeIcon.Tray,
        _ => TreeIcon.File,
    };

    /// <summary>
    /// Adds files by root-relative path ("Mods\a\b.package"), creating the folders on the way. A folder the user
    /// locked is marked as such; with <paramref name="offerLock"/>, every other folder can be locked from its row.
    /// </summary>
    private sealed class Builder(string rootName, LockSet locks, bool offerLock)
    {
        private readonly PlanTreeNode _root = new(rootName, TreeIcon.Folder);
        private readonly Dictionary<string, PlanTreeNode> _folders = new(StringComparer.OrdinalIgnoreCase);

        public bool HasFiles { get; private set; }

        public PlanTreeNode AddFile(string path, TreeIcon icon)
        {
            HasFiles = true;
            var parts = path.Split(Path.DirectorySeparatorChar);
            var parent = _root;
            for (var i = 1; i < parts.Length - 1; i++)
            {
                var key = string.Join(Path.DirectorySeparatorChar, parts, 0, i + 1);
                if (!_folders.TryGetValue(key, out var folder))
                {
                    folder = NewFolder(parts[i], string.Join(Path.DirectorySeparatorChar, parts, 1, i));
                    _folders[key] = folder;
                    parent.Children.Add(folder);
                }

                parent = folder;
            }

            var file = new PlanTreeNode(parts[^1], icon);
            if (offerLock)
            {
                file.ModsPath = string.Join(Path.DirectorySeparatorChar, parts, 1, parts.Length - 1);
            }

            parent.Children.Add(file);
            return file;
        }

        private PlanTreeNode NewFolder(string name, string modsPath)
        {
            var folder = new PlanTreeNode(name, TreeIcon.Folder);
            var lockedBy = rootName == "Mods" ? locks.FolderLocking(modsPath) : null;
            if (lockedBy is not null && string.Equals(lockedBy, modsPath, StringComparison.OrdinalIgnoreCase))
            {
                folder.State = TreeRowState.Locked; // the folder the user locked; its subfolders just hold locked files
            }

            if (offerLock || rootName == "Mods")
            {
                folder.ModsPath = modsPath; // also in the After tree: a category's own folder is marked there too
            }

            if (offerLock)
            {
                folder.CanLock = lockedBy is null;
                folder.CanUnlock = folder.State == TreeRowState.Locked;
            }

            return folder;
        }

        /// <summary>The folder at a root-relative path, if any file was added under it.</summary>
        public PlanTreeNode? Folder(string path) =>
            string.Equals(path, rootName, StringComparison.OrdinalIgnoreCase) ? _root : _folders.GetValueOrDefault(path);

        /// <summary>Counts, conflict marks and order; folder notes from <paramref name="folderMeta"/> or the file count.</summary>
        public PlanTreeNode Finish(Func<PlanTreeNode, string?> folderMeta)
        {
            Complete(_root, folderMeta);
            return _root;
        }

        private static void Complete(PlanTreeNode node, Func<PlanTreeNode, string?> folderMeta)
        {
            if (!node.IsFolder)
            {
                node.FileCount = 1;
                node.HasConflict = node.State == TreeRowState.Conflict;
                return;
            }

            foreach (var child in node.Children)
            {
                Complete(child, folderMeta);
            }

            node.Children.Sort((a, b) => a.IsFolder != b.IsFolder
                ? (a.IsFolder ? -1 : 1)
                : NameOrder.Compare(a.Name, b.Name));
            node.FileCount = node.Children.Sum(c => c.FileCount);
            node.HasConflict = node.Children.Any(c => c.HasConflict);
            node.Meta = folderMeta(node) ?? node.FileCount.ToString("N0", CultureInfo.CurrentCulture);
        }
    }
}
