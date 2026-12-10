namespace SimsModManager.Core.Operations;

/// <summary>What a batch was for. Stored by name in <c>operations.kind</c>.</summary>
public enum OperationKind
{
    /// <summary>Files moved from Mods into Mods_Disabled.</summary>
    Disable,

    /// <summary>Files moved from Mods_Disabled back into Mods.</summary>
    Enable,

    /// <summary>Files moved into the app's trash folder ("delete").</summary>
    Trash,

    /// <summary>The game's localthumbcache.package moved into the app's trash, so the game rebuilds it.</summary>
    ClearThumbnailCache,

    /// <summary>Files moved into folders by a template (the Organize wizard), tray files into Tray.</summary>
    Organize,

    /// <summary>Packages combined into one: the merged file moves in from the app's merge folder, the originals go to the trash (and stay zipped in the merge's archive).</summary>
    Merge,

    /// <summary>A merge taken apart: the originals, unzipped and hash-checked, move back; the merged file goes to the trash.</summary>
    Unmerge,

    /// <summary>A Problems screen "Fix all": scripts or packages moved up to where the game loads them, tray files into Tray.</summary>
    FixProblems,

    /// <summary>The inverse of an earlier batch (<see cref="OperationRecord.UndoOf"/>).</summary>
    Undo,
}
