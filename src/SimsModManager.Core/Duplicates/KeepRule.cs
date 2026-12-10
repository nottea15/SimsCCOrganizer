namespace SimsModManager.Core.Duplicates;

/// <summary>Which copy of an exact duplicate stays (the Duplicates screen's "Keep" menu).</summary>
public enum KeepRule
{
    /// <summary>The one not named like a copy ("x (2).package", "x - Copy.package"); then the organized folder, then the newest.</summary>
    OriginalName,

    /// <summary>The one already in a sorted folder that the game loads; then the original name.</summary>
    OrganizedFolder,

    /// <summary>The latest file date.</summary>
    Newest,
}
