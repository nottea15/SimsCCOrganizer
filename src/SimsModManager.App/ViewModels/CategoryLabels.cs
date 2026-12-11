using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The words the library shows for categories: the user's names (Feature C) where they renamed one, otherwise the
/// built-in labels from <see cref="Labels"/>. One instance per loaded library; a rename makes a new one, and the
/// library reloads with it, so every screen shows the same name.
/// </summary>
public sealed class CategoryLabels(CategoryCatalog catalog)
{
    public static CategoryLabels Default { get; } = new(CategoryCatalog.Default);

    public CategoryCatalog Catalog { get; } = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public string Category(Category category) =>
        Catalog.NameOf(new CategoryKey(category)) ?? Labels.CategoryName(category);

    public string Subcategory(CasSubcategory subcategory) =>
        Catalog.NameOf(new CategoryKey(Core.Classification.Category.CreateASim, subcategory)) ?? Labels.SubcategoryName(subcategory);

    /// <summary>The name of any category or subcategory, built-in or the user's own.</summary>
    public string Of(CategoryKey key) =>
        key.IsCustom ? Catalog.NameOf(key) ?? "Unnamed" : key.Subcategory is { } sub ? Subcategory(sub) : Category(key.Category);

    /// <summary>"Create-a-Sim › Hair", "Holiday": a subcategory with its category, for titles and group headers.</summary>
    public string Path(CategoryKey key) => Catalog.ParentOf(key) is { } parent ? $"{Of(parent)} › {Of(key)}" : Of(key);

    /// <summary>The card's tag: the subcategory, or the category's own name when the user renamed it, or the built-in tag.</summary>
    public string Tag(FileClassification classification)
    {
        ArgumentNullException.ThrowIfNull(classification);
        return classification switch
        {
            { Category: Core.Classification.Category.CreateASim, CasSubcategory: { } sub } => Subcategory(sub),
            { Category: var category } when Catalog.NameOf(new CategoryKey(category)) is { } name => name,
            _ => Labels.TagName(classification),
        };
    }
}
