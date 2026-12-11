namespace SimsModManager.App.ViewModels;

public enum LockAction
{
    LockFiles,
    UnlockFiles,
    LockFolder,

    /// <summary>Also "Forget it" for a locked folder that isn't there any more.</summary>
    UnlockFolder,
}

/// <summary>
/// Lock or unlock files (by id) or a folder (its path under Mods), from the library's menus, a folder header, the
/// details pane or the organize preview. The shell saves it and updates every view.
/// </summary>
public sealed record LockRequest(LockAction Action, IReadOnlyList<long> FileIds, string? Folder = null)
{
    public static LockRequest ForFolder(LockAction action, string folder) => new(action, [], folder);
}
