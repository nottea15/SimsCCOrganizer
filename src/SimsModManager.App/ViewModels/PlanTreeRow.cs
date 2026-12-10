using System.Windows.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One visible line of a preview tree (mockup .tn): indented by <see cref="Depth"/>, with its icon, name, colour
/// and note. Rows are rebuilt when a folder opens or closes, so they are immutable.
/// </summary>
public sealed class PlanTreeRow
{
    internal PlanTreeRow(PlanTreeNode node, int depth, bool isExpanded, ICommand toggle)
    {
        Depth = depth;
        Name = node.Name;
        Icon = node.Icon;
        IsFolder = node.IsFolder;
        State = node.State;
        Meta = node.Meta;
        IsNew = node.IsNew;
        IsExpanded = isExpanded;
        CanExpand = node.IsFolder && node.Children.Count > 0;
        ToggleCommand = toggle;
    }

    public int Depth { get; }
    public string Name { get; }
    public TreeIcon Icon { get; }
    public bool IsFolder { get; }
    public TreeRowState State { get; }
    public string Meta { get; }
    public bool IsNew { get; }
    public bool IsExpanded { get; }
    public bool CanExpand { get; }

    /// <summary>"▾" open, "▸" closed, nothing for files and empty folders.</summary>
    public string Chevron => !CanExpand ? "" : IsExpanded ? "▾" : "▸";

    public bool IsMoved => State == TreeRowState.Moved;
    public bool IsConflict => State == TreeRowState.Conflict;
    public bool IsRemoved => State == TreeRowState.Removed;

    /// <summary>Opens or closes the folder.</summary>
    public ICommand ToggleCommand { get; }
}
