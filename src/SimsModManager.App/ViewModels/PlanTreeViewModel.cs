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
    private IReadOnlyList<PlanTreeNode> _roots = [];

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
        foreach (var root in roots)
        {
            OpenDown(root, 0);
        }

        Flatten();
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
        if (!_open.Remove(folder))
        {
            _open.Add(folder);
        }

        Flatten();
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
