namespace SimsModManager.Core.Merging;

/// <summary>What a merge does with packages that hold the same resource (only one copy can be in the merged file).</summary>
public enum CollisionPolicy
{
    /// <summary>Those packages stay out of the merge, as they are. The safe choice: nothing changes for them in-game.</summary>
    LeaveOut,

    /// <summary>They go in, and each shared resource is taken from the newer file (by file date).</summary>
    NewerWins,
}
