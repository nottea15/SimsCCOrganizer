namespace SimsModManager.Core.Duplicates;

/// <summary>Why files are grouped on the Duplicates screen.</summary>
public enum DuplicateKind
{
    /// <summary>Byte-for-byte the same file under different names or folders: removing the extras changes nothing in the game.</summary>
    ExactCopy,

    /// <summary>
    /// Packages holding exactly the same resources (same keys) with different contents: usually an old and an updated
    /// download of one item. The game loads only one of each resource, so one of them is dead weight, but which one
    /// to keep is the user's call. Never picked automatically.
    /// </summary>
    OtherVersion,
}
