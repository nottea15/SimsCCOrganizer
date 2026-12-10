namespace SimsModManager.App.ViewModels;

/// <summary>What fills the middle of the window. The library grid unless a sidebar row opened a page.</summary>
public enum ShellPage
{
    Library,
    History,

    /// <summary>Takes the details pane's place too (design/phase8.html 08a).</summary>
    Duplicates,

    /// <summary>Takes the details pane's place too (design/phase8.html 08b).</summary>
    Problems,

    /// <summary>Takes the details pane's place too (design/phase8.html 08d).</summary>
    Merged,
}
