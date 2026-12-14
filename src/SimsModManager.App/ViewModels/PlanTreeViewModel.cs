using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One side of the organize preview (Before or After): a folder tree shown as a flat list of rows, so a library of
/// 20,000 files stays a virtualized list instead of a deep control tree. Folders open and close on click; the
/// first two levels start open.
/// </summary>
public sealed partial class PlanTreeViewModel : ViewModelBase
{
    /// <summary>Folders this many levels deep (Mods = 0) start open: categories show, creators stay closed.</summary>
    public const int OpenLevels = 2;

    private readonly HashSet<PlanTreeNode> _open = [];
    private readonly Dictionary<string, PlanTreeNode> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PlanTreeNode, string> _paths = [];
    private IReadOnlyList<PlanTreeNode> _roots = [];

    /// <summary>
    /// A folder was opened or closed by a click: its path from the root ("Mods\CAS") and whether it is open now.
    /// The preview uses it to open the same folder in the other tree ("Keep Before and After in step").
    /// </summary>
    internal Action<string, bool>? FolderToggled { get; set; }

    /// <summary>Set for the Before tree: what "Lock" on a row does. Null: no Lock buttons (the After tree).</summary>
    internal Action<PlanTreeNode>? LockRequested { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PlanTreeRow> Rows { get; private set; } = [];

    /// <summary>Shows only the files with a name conflict, and the folders that lead to them, all open.</summary>
    [ObservableProperty]
    public partial bool ConflictsOnly { get; set; }

    partial void OnConflictsOnlyChanged(bool value) => Flatten();

    internal void Load(IReadOnlyList<PlanTreeNode> roots)
    {
        _roots = roots;
        _open.Clear();
        _byPath.Clear();
        _paths.Clear();
        foreach (var root in roots)
        {
            Index(root, root.Name);
            OpenDown(root, 0);
        }

        Flatten();
    }

    /// <summary>Opens every folder, down to the files.</summary>
    internal void ExpandAll()
    {
        foreach (var folder in _paths.Keys.Where(n => n.IsFolder))
        {
            _open.Add(folder);
        }

        Flatten();
    }

    /// <summary>Closes every folder but the roots, so the top-level folders show as one short list.</summary>
    internal void CollapseAll()
    {
        _open.Clear();
        _open.UnionWith(_roots.Where(r => r.IsFolder));
        Flatten();
    }

    /// <summary>Opens or closes the folder at this path, if this tree has one (the other tree's click, kept in step).</summary>
    internal void SetOpen(string path, bool open)
    {
        if (!_byPath.TryGetValue(path, out var folder) || !folder.IsFolder || _open.Contains(folder) == open)
        {
            return;
        }

        if (open)
        {
            // Its parents too, or the opened folder would stay out of sight.
            for (var cut = path.Length; cut > 0; cut = path.LastIndexOf('\\', cut - 1))
            {
                if (_byPath.TryGetValue(path[..cut], out var parent))
                {
                    _open.Add(parent);
                }
            }
        }
        else
        {
            _open.Remove(folder);
        }

        Flatten();
    }

    private void Index(PlanTreeNode node, string path)
    {
        _byPath.TryAdd(path, node);
        _paths[node] = path;
        foreach (var child in node.Children)
        {
            Index(child, path + "\\" + child.Name);
        }
    }

    private void OpenDown(PlanTreeNode folder, int level)
    {
        if (!folder.IsFolder || level >= OpenLevels)
        {
            return;
        }

        _open.Add(folder);
        foreach (var child in folder.Children)
        {
            OpenDown(child, level + 1);
        }
    }

    private void Toggle(PlanTreeNode folder)
    {
        var open = !_open.Remove(folder);
        if (open)
        {
            _open.Add(folder);
        }

        Flatten();
        if (_paths.TryGetValue(folder, out var path))
        {
            FolderToggled?.Invoke(path, open);
        }
    }

    private void Flatten()
    {
        var rows = new List<PlanTreeRow>();
        foreach (var root in _roots)
        {
            Add(root, 0, rows);
        }

        Rows = rows;
    }

    private void Add(PlanTreeNode node, int depth, List<PlanTreeRow> rows)
    {
        if (ConflictsOnly && !node.HasConflict)
        {
            return;
        }

        var open = ConflictsOnly || _open.Contains(node);
        var lockCommand = LockRequested is { } lockRow ? new RelayCommand(() => lockRow(node)) : null;
        rows.Add(new PlanTreeRow(node, depth, open, new RelayCommand(() => Toggle(node), () => !ConflictsOnly), lockCommand));
        if (node.IsFolder && open)
        {
            foreach (var child in node.Children)
            {
                Add(child, depth + 1, rows);
            }
        }
    }
}
