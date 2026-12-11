namespace SimsModManager.Core.Organizing;

/// <summary>Why organize moves a file: the preview explains moves with it.</summary>
public enum MoveReason
{
    /// <summary>To the folders the template gives it.</summary>
    Template,

    /// <summary>A script, to its folder one level under Mods (the game loads scripts no deeper).</summary>
    ScriptFolder,

    /// <summary>The package named like a script, kept in the script's folder.</summary>
    KeptWithScript,

    /// <summary>A tray file found in Mods, to the Tray folder where the game looks for it.</summary>
    Tray,

    /// <summary>Into the folder the user chose for its category or subcategory (Feature F).</summary>
    OwnFolder,
}
