namespace SimsModManager.Core.Categories;

/// <summary>
/// The user's settings for one category. Null keeps the built-in name, or lets the template decide the folder.
/// </summary>
/// <param name="Key">The category: a built-in one, or one of the user's own (<see cref="CategoryKey.Custom"/>).</param>
/// <param name="Name">Its label and (made folder-safe) its folder name.</param>
/// <param name="ShortName">Its <c>{Cat}</c> prefix (top-level categories only).</param>
/// <param name="Folder">
/// Its own folder under Mods (Feature F: "Mods\CC Hair is my Hair folder"), with <c>\</c> between levels.
/// </param>
/// <param name="Parent">
/// For one of the user's own categories (Feature D): the category it is a subcategory of (one level only, like Hair
/// under Create-a-Sim), or null for a category of its own.
/// </param>
/// <param name="Color">For one of the user's own top-level categories: its colour family (see <see cref="CategoryColors"/>).</param>
public sealed record CategoryEntry(
    CategoryKey Key, string? Name, string? ShortName = null, string? Folder = null, CategoryKey? Parent = null, string? Color = null);
