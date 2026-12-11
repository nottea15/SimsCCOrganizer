using Avalonia.Media;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Which color family an item uses (pink CAS, blue Build/Buy, …). Views turn the flags into style classes
/// (<c>Classes.cas="{Binding Style.IsCas}"</c>) so the actual colors stay in the XAML tokens.
/// </summary>
public sealed record CategoryStyle(bool IsCas, bool IsBb, bool IsScript, bool IsTuning, bool IsPose, bool IsDanger)
{
    public bool IsDefault => !(IsCas || IsBb || IsScript || IsTuning || IsPose || IsDanger);

    public static CategoryStyle For(Category category, FileProblems problems = FileProblems.None) =>
        category == Category.Corrupt || (problems & (FileProblems.Corrupt | FileProblems.EmptyFile)) != 0
            ? new(false, false, false, false, false, IsDanger: true)
            : new(
                category == Category.CreateASim,
                category == Category.BuildBuy,
                category == Category.ScriptMod,
                category == Category.Tuning,
                category == Category.PoseAnimation,
                IsDanger: false);

    /// <summary>
    /// The style of the category a file is shown in: a built-in one's family, or the colour the user chose for a category
    /// of their own (its subcategories take it too; one under a built-in category takes that category's).
    /// </summary>
    public static CategoryStyle For(CategoryKey key, CategoryCatalog catalog, FileProblems problems = FileProblems.None)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if ((problems & (FileProblems.Corrupt | FileProblems.EmptyFile)) != 0 || catalog.ColorOf(key) is not { } color)
        {
            return For(catalog.TopOf(key).Category, problems);
        }

        return new(color == CategoryColors.Pink, color == CategoryColors.Blue, color == CategoryColors.Violet,
            color == CategoryColors.Amber, color == CategoryColors.Teal, IsDanger: false);
    }

    /// <summary>The sidebar swatch of a category, built-in or the user's own.</summary>
    public static Color Swatch(CategoryKey key, CategoryCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog.ColorOf(key) is { } color ? SwatchOf(color) : Swatch(catalog.TopOf(key).Category);
    }

    /// <summary>A colour family's swatch (the Categories screen's colour picker too).</summary>
    public static Color SwatchOf(string color) => color switch
    {
        CategoryColors.Pink => Swatch(Category.CreateASim),
        CategoryColors.Blue => Swatch(Category.BuildBuy),
        CategoryColors.Violet => Swatch(Category.ScriptMod),
        CategoryColors.Amber => Swatch(Category.Tuning),
        CategoryColors.Teal => Swatch(Category.PoseAnimation),
        _ => Swatch(Category.Unknown),
    };

    /// <summary>The swatch color in the sidebar. Kept in sync with the category tokens in Styles/Tokens.axaml.</summary>
    public static Color Swatch(Category category) => category switch
    {
        Category.CreateASim => Color.Parse("#F06BA8"),
        Category.BuildBuy => Color.Parse("#4C8DF6"),
        Category.ScriptMod => Color.Parse("#8B5CF6"),
        Category.Tuning => Color.Parse("#F5A524"),
        Category.PoseAnimation => Color.Parse("#14B8C4"),
        Category.Corrupt => Color.Parse("#EF4444"),
        _ => Color.Parse("#64748B"),
    };
}
