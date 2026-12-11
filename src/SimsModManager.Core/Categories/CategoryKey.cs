using System.Globalization;
using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Categories;

/// <summary>
/// Which category something is about: a built-in category, a Create-a-Sim subcategory, or one of the user's own
/// categories (Feature D, <see cref="CustomId"/> = its row in the database). Everything refers to categories by key,
/// never by name, so renaming one can't lose anything attached to it.
/// </summary>
/// <remarks>
/// <see cref="IsSubcategory"/> and <see cref="Parent"/> describe built-in keys only: where one of the user's own
/// categories sits is a setting, so ask the <see cref="CategoryCatalog"/> (<c>ParentOf</c>, <c>IsSubcategory</c>).
/// </remarks>
public readonly record struct CategoryKey(Category Category, CasSubcategory? Subcategory = null, long CustomId = 0)
{
    private const string CustomPrefix = "custom:";

    /// <summary>One of the user's own categories (or subcategories).</summary>
    public static CategoryKey Custom(long id) => new(Category.Unknown, null, id);

    public bool IsCustom => CustomId != 0;

    /// <summary>A built-in Create-a-Sim subcategory.</summary>
    public bool IsSubcategory => !IsCustom && Subcategory is not null;

    /// <summary>The category a built-in subcategory belongs to (itself for a category).</summary>
    public CategoryKey Parent => IsCustom ? this : new(Category);

    /// <summary>
    /// "CreateASim", "CreateASim/Hair": how the database stores a built-in one (enum names, so they never change);
    /// "custom:12" for the user's own.
    /// </summary>
    public string Code => IsCustom ? CustomPrefix + CustomId.ToString(CultureInfo.InvariantCulture)
        : Subcategory is { } sub ? $"{Category}/{sub}" : Category.ToString();

    /// <summary>The built-in key for what the classifier detected: Create-a-Sim files by subcategory.</summary>
    public static CategoryKey Of(Category category, CasSubcategory? subcategory) =>
        category == Category.CreateASim && subcategory is { } sub ? new(category, sub) : new(category);

    public static bool TryParse(string? code, out CategoryKey key)
    {
        key = default;
        if (string.IsNullOrEmpty(code))
        {
            return false;
        }

        if (code.StartsWith(CustomPrefix, StringComparison.Ordinal))
        {
            if (long.TryParse(code.AsSpan(CustomPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0)
            {
                key = Custom(id);
                return true;
            }

            return false;
        }

        var slash = code.IndexOf('/', StringComparison.Ordinal);
        var categoryText = slash < 0 ? code : code[..slash];
        if (!Enum.TryParse<Category>(categoryText, ignoreCase: false, out var category) || !Enum.IsDefined(category))
        {
            return false;
        }

        if (slash < 0)
        {
            key = new CategoryKey(category);
            return true;
        }

        if (!Enum.TryParse<CasSubcategory>(code[(slash + 1)..], ignoreCase: false, out var sub) || !Enum.IsDefined(sub))
        {
            return false;
        }

        key = new CategoryKey(category, sub);
        return true;
    }

    public override string ToString() => Code;
}
