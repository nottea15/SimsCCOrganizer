using System.Windows.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One visible line of a preview tree (mockup .tn): indented by <see cref="Depth"/>, with its icon, name, colour
/// and note. Rows are rebuilt when a folder opens or closes, so they are immutable.
/// </summary>
public sealed class PlanTreeRow
{
    internal PlanTreeRow(PlanTreeNode node, int depth, bool isExpanded, ICommand toggle, ICommand? lockCommand = null)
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
        LockCommand = node.CanLock || node.CanUnlock ? lockCommand : null;
        IsUnlock = node.CanUnlock;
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
    public bool IsLocked => State == TreeRowState.Locked;

    /// <summary>"Lock" or "Unlock" on hover (Before tree only): null where neither is offered.</summary>
    public ICommand? LockCommand { get; }

    public bool HasLockButton => LockCommand is not null;

    /// <summary>The hover button unlocks (the row is locked) rather than locks.</summary>
    public bool IsUnlock { get; }

    public string LockLabel => IsUnlock ? "Unlock" : "Lock";

    public string LockTip => IsUnlock
        ? (IsFolder ? "Unlock: organize may move what's in this folder again." : "Unlock: organize may move this file again.")
        : "Lock: organize leaves it where it is, this time and every time after.";

    /// <summary>Opens or closes the folder.</summary>
    public ICommand ToggleCommand { get; }
}
