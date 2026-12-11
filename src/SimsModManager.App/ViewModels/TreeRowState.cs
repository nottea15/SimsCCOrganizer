namespace SimsModManager.App.ViewModels;

/// <summary>A tree row's colour in the organize preview (mockup .tn.mv, .tn.cf, .tn.out).</summary>
public enum TreeRowState
{
    /// <summary>Unchanged.</summary>
    None,

    /// <summary>Moves (before) or was moved here (after): blue.</summary>
    Moved,

    /// <summary>Its name was taken where it goes, so it gets " (2)": amber.</summary>
    Conflict,

    /// <summary>Locked (on its own or with its folder): stays where it is. Blue background and a lock.</summary>
    Locked,

    /// <summary>A folder the plan leaves empty and tidies away: faded and struck through.</summary>
    Removed,
}
