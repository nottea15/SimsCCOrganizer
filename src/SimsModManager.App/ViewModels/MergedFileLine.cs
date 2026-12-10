namespace SimsModManager.App.ViewModels;

/// <summary>An original inside a merged package, as the Merged page lists it: its name and size.</summary>
public sealed record MergedFileLine(string Name, string Size, string Path);
