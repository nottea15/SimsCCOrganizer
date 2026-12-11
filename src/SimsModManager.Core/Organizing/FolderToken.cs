namespace SimsModManager.Core.Organizing;

/// <summary>
/// A placeholder in a folder pattern: <c>{Category}</c>, <c>{Subcategory}</c>, <c>{Creator}</c>, and <c>{Cat}</c>,
/// the category's short name for prefixes (<c>{Cat}_{Subcategory}</c> → <c>CAS_Hair</c>).
/// </summary>
public enum FolderToken
{
    Category,
    Subcategory,
    Creator,
    Cat,
}
