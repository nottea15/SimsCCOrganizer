using SimsModManager.Core.Classification;
using SimsModManager.Core.Organizing;

namespace SimsModManager.Core.Categories;

/// <summary>
/// The names a library uses for its categories: the built-in ones (<see cref="FolderNames"/>), with the user's renames
/// on top. A renamed category has one name for both its label and its folder (owner's answer, 2026-12-11); a category
/// that isn't renamed keeps today's folder name, so nothing moves for someone who never renames. Immutable: a change
/// makes a new catalog, which the library and Organize then both read.
/// </summary>
public sealed class CategoryCatalog
{
    private const string TrayFolder = "Tray";

    private readonly Dictionary<CategoryKey, CategoryName> _names = [];

    public CategoryCatalog(IEnumerable<CategoryName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        foreach (var entry in names)
        {
            if (!IsRenamable(entry.Key))
            {
                continue;
            }

            var name = Clean(entry.Name);
            var shortName = entry.Key.IsSubcategory ? null : Clean(entry.ShortName); // {Cat} is a category's prefix only
            if (name is null && shortName is null)
            {
                _names.Remove(entry.Key);
                continue;
            }

            _names[entry.Key] = new CategoryName(entry.Key, name, shortName);
        }
    }

    /// <summary>No renames: every name is the built-in one.</summary>
    public static CategoryCatalog Default { get; } = new([]);

    /// <summary>
    /// The categories that can be renamed, in the Categories screen's order: the ones Organize sorts into folders.
    /// Tray files, archives, config, junk and damaged files never get a category folder, so naming them means nothing.
    /// </summary>
    public static IReadOnlyList<CategoryKey> Renamable { get; } =
    [
        new(Category.CreateASim),
        .. CasOrder.Select(s => new CategoryKey(Category.CreateASim, s)),
        new(Category.BuildBuy),
        new(Category.ScriptMod),
        new(Category.Tuning),
        new(Category.PoseAnimation),
        new(Category.Unknown),
    ];

    private static IEnumerable<CasSubcategory> CasOrder =>
        Enum.GetValues<CasSubcategory>().Where(s => s != CasSubcategory.Other).Append(CasSubcategory.Other);

    public static bool IsRenamable(CategoryKey key) => Renamable.Contains(key);

    /// <summary>The user's renames, in <see cref="Renamable"/> order.</summary>
    public IReadOnlyList<CategoryName> Names => [.. Renamable.Where(_names.ContainsKey).Select(k => _names[k])];

    public bool IsEmpty => _names.Count == 0;

    /// <summary>The user's name for <paramref name="key"/>, or null when it has the built-in one.</summary>
    public string? NameOf(CategoryKey key) => _names.GetValueOrDefault(key)?.Name;

    /// <summary>The user's short name for a category, or null when it has the built-in one.</summary>
    public string? ShortNameOf(Category category) => _names.GetValueOrDefault(new CategoryKey(category))?.ShortName;

    /// <summary>The folder name for a category: the user's name made folder-safe, or the built-in one.</summary>
    public string FolderOf(Category category) => FolderOrDefault(NameOf(new CategoryKey(category)), FolderNames.Of(category));

    /// <summary>The <c>{Cat}</c> prefix: the user's short name made folder-safe, or the built-in one.</summary>
    public string ShortFolderOf(Category category) => FolderOrDefault(ShortNameOf(category), FolderNames.ShortOf(category));

    public string FolderOf(CasSubcategory subcategory) =>
        FolderOrDefault(NameOf(new CategoryKey(Category.CreateASim, subcategory)), FolderNames.Of(subcategory));

    /// <summary>Why the name of <paramref name="key"/> can't be used, or null when it can (or isn't renamed).</summary>
    public string? NameProblem(CategoryKey key)
    {
        if (NameOf(key) is not { } name)
        {
            return null;
        }

        var folder = FolderNameSanitizer.Sanitize(name);
        if (folder is null)
        {
            return "A name needs at least one letter or digit.";
        }

        if (string.Equals(folder, TrayFolder, StringComparison.OrdinalIgnoreCase))
        {
            return "“Tray” is the game's own folder for saved Sims and lots.";
        }

        // Any(), not FirstOrDefault() == default: default(CategoryKey) is Unknown ("Other"), a real sibling.
        var clash = Siblings(key).Any(other => string.Equals(FolderOf(other), folder, StringComparison.OrdinalIgnoreCase))
            || (!key.IsSubcategory && IsFlatFolder(folder, FolderOf(Category.CreateASim), key.Category));
        return !clash ? null
            : key.IsSubcategory ? $"Another subcategory already uses the folder name “{folder}”."
            : $"Another category already uses the folder name “{folder}”.";
    }

    /// <summary>Why the short name of a category can't be used, or null when it can (or isn't changed).</summary>
    public string? ShortNameProblem(Category category)
    {
        if (ShortNameOf(category) is not { } shortName)
        {
            return null;
        }

        var folder = FolderNameSanitizer.Sanitize(shortName);
        if (folder is null)
        {
            return "A short name needs at least one letter or digit.";
        }

        if (string.Equals(folder, TrayFolder, StringComparison.OrdinalIgnoreCase))
        {
            return "“Tray” is the game's own folder for saved Sims and lots.";
        }

        // Unique, or {Cat}_{Subcategory} would put two categories into one folder.
        var clash = Renamable.Where(k => !k.IsSubcategory && k.Category != category)
            .Any(other => string.Equals(ShortFolderOf(other.Category), folder, StringComparison.OrdinalIgnoreCase))
            || IsFlatFolder(folder, ShortFolderOf(Category.CreateASim), category);
        return clash ? $"Another category already uses the short name “{folder}”." : null;
    }

    // The built-in flat templates join a category and a subcategory with "_" ({Cat}_{Subcategory}: "CAS_Hair"). Another
    // category whose folder is such a pair would share it with Create-a-Sim's subcategory, so it counts as taken.
    private bool IsFlatFolder(string folder, string casFolder, Category category) =>
        category != Category.CreateASim
        && Enum.GetValues<CasSubcategory>().Any(sub => string.Equals($"{casFolder}_{FolderOf(sub)}", folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when no renamed name or short name has a problem: the catalog can be saved.</summary>
    public bool IsValid => Renamable.All(k => NameProblem(k) is null && (k.IsSubcategory || ShortNameProblem(k.Category) is null));

    /// <summary>The same catalog with <paramref name="name"/> set (a null or blank name/short name resets it).</summary>
    public CategoryCatalog With(CategoryName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new CategoryCatalog([.. _names.Values.Where(n => n.Key != name.Key), name]);
    }

    private string FolderOf(CategoryKey key) =>
        key.Subcategory is { } sub ? FolderOf(sub) : FolderOf(key.Category);

    private static IEnumerable<CategoryKey> Siblings(CategoryKey key) =>
        Renamable.Where(k => k != key && k.IsSubcategory == key.IsSubcategory && (!key.IsSubcategory || k.Category == key.Category));

    private static string FolderOrDefault(string? name, string builtIn) =>
        name is null ? builtIn : FolderNameSanitizer.Sanitize(name) ?? builtIn;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
