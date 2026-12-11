using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Categories;

/// <summary>
/// Which category a setting is about: a built-in category, or a Create-a-Sim subcategory. Settings refer to categories
/// by key, never by name, so renaming one can't lose anything attached to it.
/// </summary>
public readonly record struct CategoryKey(Category Category, CasSubcategory? Subcategory = null)
{
    public bool IsSubcategory => Subcategory is not null;

    /// <summary>The category a subcategory belongs to (itself for a category).</summary>
    public CategoryKey Parent => new(Category);

    /// <summary>"CreateASim", "CreateASim/Hair": how the database stores it. Enum names, so they never change.</summary>
    public string Code => Subcategory is { } sub ? $"{Category}/{sub}" : Category.ToString();

    public static bool TryParse(string? code, out CategoryKey key)
    {
        key = default;
        if (string.IsNullOrEmpty(code))
        {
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
