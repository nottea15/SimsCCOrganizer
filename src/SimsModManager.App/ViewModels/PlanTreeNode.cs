namespace SimsModManager.App.ViewModels;

/// <summary>
/// One folder or file in a preview tree. Built off the UI thread by <see cref="PlanTree"/>; the
/// <see cref="PlanTreeViewModel"/> shows the nodes as rows and remembers which folders are open.
/// </summary>
internal sealed class PlanTreeNode(string name, TreeIcon icon)
{
    public string Name { get; } = name;
    public TreeIcon Icon { get; } = icon;
    public bool IsFolder => Icon == TreeIcon.Folder;
    public List<PlanTreeNode> Children { get; } = [];

    public TreeRowState State { get; set; }

    /// <summary>The right-hand note: "→ moves", "kept together", a file count…</summary>
    public string Meta { get; set; } = "";

    /// <summary>Its path under Mods ("a\b.package", "a\b"), for "Lock"; null for the roots and anything in Tray.</summary>
    public string? ModsPath { get; set; }

    /// <summary>"Lock" may be offered on this row: not locked yet, and not inside a locked folder.</summary>
    public bool CanLock { get; set; }

    /// <summary>"Unlock" may be offered on this row: the folder the user locked, or a file locked on its own (not one locked with its folder).</summary>
    public bool CanUnlock { get; set; }

    /// <summary>A folder the plan creates (the "NEW" badge).</summary>
    public bool IsNew { get; set; }

    /// <summary>Files at or below this node.</summary>
    public int FileCount { get; set; }

    /// <summary>This node or one below it has <see cref="TreeRowState.Conflict"/>: kept by the "conflicts only" view.</summary>
    public bool HasConflict { get; set; }
}
