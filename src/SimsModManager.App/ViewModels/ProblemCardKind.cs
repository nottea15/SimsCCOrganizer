namespace SimsModManager.App.ViewModels;

/// <summary>The Problems page's cards, in the order they're shown (the ones that stop mods loading first).</summary>
public enum ProblemCardKind
{
    ScriptsTooDeep,
    Damaged,
    TrayInMods,
    PackagesTooDeep,
    Conflicts,
    Archives,
    Unreadable,
    Duplicates,
}
