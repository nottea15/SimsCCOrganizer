namespace SimsModManager.Core.Organizing;

/// <summary>A rule an organize plan must keep (CLAUDE.md rule 7 and the journal's own). One per <see cref="PlanViolation"/>.</summary>
public enum PlanRule
{
    /// <summary>Files only move within Mods, or from Mods to Tray: nothing leaves the Sims 4 folder.</summary>
    OutsideMods,

    /// <summary>Resource.cfg tells the game how to load Mods; it never moves.</summary>
    ResourceCfg,

    /// <summary>Scripts at most one folder under Mods.</summary>
    ScriptDepth,

    /// <summary>Packages no deeper than Resource.cfg allows.</summary>
    PackageDepth,

    /// <summary>A script and its same-named package stay in one folder.</summary>
    ScriptPair,

    /// <summary>Tray files go to Tray, and nothing else does.</summary>
    Tray,

    /// <summary>Two files in one place: nothing is ever overwritten.</summary>
    Collision,

    /// <summary>A move into a folder that neither exists nor is created first.</summary>
    MissingFolder,

    /// <summary>A file moved more than once in one plan.</summary>
    MovedTwice,

    /// <summary>A move of a file the library doesn't have there.</summary>
    UnknownFile,

    /// <summary>Organize never deletes or trashes.</summary>
    Delete,

    /// <summary>A locked file moves, or a locked folder is removed: the user said to leave them alone.</summary>
    Locked,
}
