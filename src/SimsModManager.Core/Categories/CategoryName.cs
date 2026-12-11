namespace SimsModManager.Core.Categories;

/// <summary>
/// The user's names for one category: <paramref name="Name"/> is its label and (made folder-safe) its folder name,
/// <paramref name="ShortName"/> its <c>{Cat}</c> prefix (top-level categories only). Null keeps the built-in one.
/// </summary>
public sealed record CategoryName(CategoryKey Key, string? Name, string? ShortName = null);
