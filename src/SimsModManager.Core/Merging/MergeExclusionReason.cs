namespace SimsModManager.Core.Merging;

/// <summary>Why a selected file stays out of a merge.</summary>
public enum MergeExclusionReason
{
    /// <summary>Script mods (.ts4script) are never merged: the game loads them differently.</summary>
    Script,

    /// <summary>Tuning mods are left out: merged tuning is hard to update and to debug.</summary>
    Tuning,

    /// <summary>Not a Create-a-Sim or Build/Buy package (unknown content, poses, archives, tray files…).</summary>
    NotCasOrBuildBuy,

    /// <summary>In Mods_Disabled: the merged file would load what the user switched off.</summary>
    Disabled,

    /// <summary>Damaged, empty, or unreadable during the last scan.</summary>
    Damaged,

    /// <summary>Missing or unreadable now (moved, deleted or locked since the scan): its resources couldn't be listed.</summary>
    CantRead,

    /// <summary>Holds a resource another selected package holds too, and the policy is <see cref="CollisionPolicy.LeaveOut"/>.</summary>
    SharesResources,
}
