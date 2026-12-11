using Avalonia.Media;

namespace SimsModManager.App.ViewModels;

/// <summary>A colour a new category of its own can take: the family's name (saved) and its swatch (shown).</summary>
public sealed record ColorChoice(string Family, Color Swatch);
