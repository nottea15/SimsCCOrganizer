namespace SimsModManager.Core.Categories;

/// <summary>
/// A category's own folder under Mods (<paramref name="Path"/>, <c>\</c> between levels), and whether it is the
/// subcategory's own (Hair → <c>CC Hair</c>) or its category's (Create-a-Sim → <c>CC</c>), where the template's
/// subcategory level still goes inside.
/// </summary>
public sealed record OwnFolder(string Path, bool IsSubcategory);
