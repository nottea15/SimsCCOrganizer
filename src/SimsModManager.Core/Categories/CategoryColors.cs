namespace SimsModManager.Core.Categories;

/// <summary>
/// The colour families a category of the user's own can take: the built-in categories' own families, so cards,
/// tags and swatches keep using the theme's tokens. Stored by name, never as a hex value.
/// </summary>
public static class CategoryColors
{
    public const string Pink = "pink";
    public const string Blue = "blue";
    public const string Violet = "violet";
    public const string Amber = "amber";
    public const string Teal = "teal";
    public const string Slate = "slate";

    public static IReadOnlyList<string> All { get; } = [Teal, Violet, Amber, Pink, Blue, Slate];

    /// <summary>A known family, or <see cref="Slate"/> for anything else (a value from a newer version, or none).</summary>
    public static string Normalize(string? color) =>
        color is not null && All.Contains(color) ? color : Slate;
}
