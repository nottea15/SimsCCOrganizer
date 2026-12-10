using System.Globalization;
using SimsModManager.Core.Files;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Builds the organize preview's two trees from a plan: "Before" is the library as it is, each file marked with
/// what happens to it; "After" is where every file ends up. Pure, so it runs off the UI thread.
/// </summary>
internal static class PlanTree
{
    public static PlanTreeNode Before(IReadOnlyList<OrganizeItem> items, OrganizePlan plan)
    {
        var moves = plan.Moves.ToDictionary(m => m.From, StringComparer.OrdinalIgnoreCase);
        var emptied = FoldersOf(plan, StepAction.DeleteDirectoryIfEmpty);
        var tree = new Builder("Mods");
        foreach (var item in items)
        {
            var path = Path.Combine("Mods", item.RelativePath);
            var node = tree.AddFile(path, IconOf(item.Kind));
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

        return tree.Finish(folder => folder.State == TreeRowState.Removed ? "emptied" : null);
    }

    /// <summary>Mods as it will be, and Tray when tray files go there (only those: Tray isn't in the library).</summary>
    public static IReadOnlyList<PlanTreeNode> After(IReadOnlyList<OrganizeItem> items, OrganizePlan plan)
    {
        var moves = plan.Moves.ToDictionary(m => m.From, StringComparer.OrdinalIgnoreCase);
        var created = FoldersOf(plan, StepAction.CreateDirectory);
        var mods = new Builder("Mods");
        var tray = new Builder("Tray");
        foreach (var item in items)
        {
            var from = Path.Combine("Mods", item.RelativePath);
            if (!moves.TryGetValue(from, out var move))
            {
                mods.AddFile(from, IconOf(item.Kind));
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

        var trees = new List<PlanTreeNode> { mods.Finish(_ => null) };
        if (tray.HasFiles)
        {
            trees.Add(tray.Finish(_ => null));
        }

        return trees;
    }

    /// <summary>Like Explorer: "_Unknown Creator" before letters, "v2" before "v10", case ignored.</summary>
    private static readonly StringComparer NameOrder =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    private static HashSet<string> FoldersOf(OrganizePlan plan, StepAction action) =>
        plan.Operation.Steps.Where(s => s.Action == action).Select(s => s.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static int Depth(string relativePath) => relativePath.Count(c => c == Path.DirectorySeparatorChar);

    private static TreeIcon IconOf(FileKind kind) => kind switch
    {
        FileKind.Script => TreeIcon.Script,
        FileKind.TrayItem => TreeIcon.Tray,
        _ => TreeIcon.File,
    };

    /// <summary>Adds files by root-relative path ("Mods\a\b.package"), creating the folders on the way.</summary>
    private sealed class Builder(string rootName)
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
                    folder = new PlanTreeNode(parts[i], TreeIcon.Folder);
                    _folders[key] = folder;
                    parent.Children.Add(folder);
                }

                parent = folder;
            }

            var file = new PlanTreeNode(parts[^1], icon);
            parent.Children.Add(file);
            return file;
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
