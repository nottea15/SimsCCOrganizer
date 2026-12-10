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

    /// <summary>The inverse of an earlier batch (<see cref="OperationRecord.UndoOf"/>).</summary>
    Undo,
}
