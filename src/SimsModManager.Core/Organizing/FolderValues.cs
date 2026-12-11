using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// What a folder pattern can say about one file, as folder names: its category (<c>{Category}</c>), the category's
/// short name (<c>{Cat}</c>), its subcategory and its creator. A null value leaves that token empty. The names come
/// from the library's <see cref="CategoryCatalog"/> (the user's renames), so the template itself never needs to know
/// where they came from. <paramref name="Creator"/> is null when the planner has no creator to give (or it passes
/// <see cref="FolderNames.UnknownCreator"/>).
/// </summary>
public sealed record FolderValues(string Category, string CategoryShort, string? Subcategory, string? Creator)
{
    /// <summary>The names for a classification; a subcategory only for Create-a-Sim (Build/Buy has none yet).</summary>
    public FolderValues(Category category, CasSubcategory? subcategory, string? creator, CategoryCatalog? names = null)
        : this(
            (names ?? CategoryCatalog.Default).FolderOf(category),
            (names ?? CategoryCatalog.Default).ShortFolderOf(category),
            category == Classification.Category.CreateASim && subcategory is { } sub ? (names ?? CategoryCatalog.Default).FolderOf(sub) : null,
            creator)
    {
    }
}
