using SimsModManager.Core.Classification;
using SimsModManager.Core.Organizing;

namespace SimsModManager.Core.Categories;

/// <summary>
/// Every category a library knows: the built-in ones (<see cref="FolderNames"/>) with the user's renames (Feature C)
/// and own folders (Feature F) on top, and the user's own categories and subcategories (Feature D). A renamed category
/// has one name for both its label and its folder (owner's answer, 2026-12-11); a category that isn't renamed keeps
/// today's folder name, so nothing moves for someone who never renames. Immutable: a change makes a new catalog, which
/// the library and Organize then both read.
/// </summary>
public sealed class CategoryCatalog
{
    private const string TrayFolder = "Tray";
    private const string UnnamedFolder = "Unnamed";

    private readonly Dictionary<CategoryKey, CategoryEntry> _builtIn = [];
    private readonly Dictionary<CategoryKey, CategoryEntry> _custom = [];

    public CategoryCatalog(IEnumerable<CategoryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var entry in entries)
        {
            if (entry.Key.IsCustom)
            {
                // One of the user's own: always has a name (blank shows as a problem), sits under a parent or not.
                var isSub = entry.Parent is not null;
                _custom[entry.Key] = new CategoryEntry(
                    entry.Key,
                    Clean(entry.Name) ?? "",
                    isSub ? null : Clean(entry.ShortName),
                    CleanFolder(entry.Folder),
                    entry.Parent,
                    isSub ? null : CategoryColors.Normalize(entry.Color));
                continue;
            }

            if (!IsRenamable(entry.Key))
            {
                continue;
            }

            var name = Clean(entry.Name);
            var shortName = entry.Key.IsSubcategory ? null : Clean(entry.ShortName); // {Cat} is a category's prefix only
            // Script mods have no folder of their own: the ones that load stay where they are (their settings live there).
            var folder = entry.Key == new CategoryKey(Category.ScriptMod) ? null : CleanFolder(entry.Folder);
            if (name is null && shortName is null && folder is null)
            {
                _builtIn.Remove(entry.Key);
                continue;
            }

            _builtIn[entry.Key] = new CategoryEntry(entry.Key, name, shortName, folder);
        }
    }

    /// <summary>No renames, no own folders, no categories of the user's own.</summary>
    public static CategoryCatalog Default { get; } = new([]);

    /// <summary>
    /// The built-in categories that can be renamed, in the Categories screen's order: the ones Organize sorts into
    /// folders. Tray files, archives, config, junk and damaged files never get a category folder, so naming them means
    /// nothing.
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

    /// <summary>
    /// Every category in the Categories screen's order: each built-in category, its built-in subcategories, then the
    /// user's subcategories of it; then the user's own categories, each followed by its subcategories.
    /// </summary>
    public IReadOnlyList<CategoryKey> Keys => field ??= BuildKeys();

    /// <summary>Where <paramref name="key"/> is in <see cref="Keys"/>, or -1.</summary>
    public int IndexOf(CategoryKey key) => Order.GetValueOrDefault(key, -1);

    // Worked out on first use (a benign race: two threads would build the same thing); the catalog never changes.
    private Dictionary<CategoryKey, int> Order => field ??= Keys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);

    private List<CategoryKey> BuildKeys()
    {
        var keys = new List<CategoryKey>();
        foreach (var key in Renamable)
        {
            keys.Add(key);
            if (key == new CategoryKey(Category.CreateASim, CasSubcategory.Other))
            {
                keys.AddRange(CustomChildren(new CategoryKey(Category.CreateASim))); // after Create-a-Sim's own subcategories
            }
            else if (!key.IsSubcategory && key.Category != Category.CreateASim)
            {
                keys.AddRange(CustomChildren(key));
            }
        }

        // A category whose parent is gone (or is itself a subcategory) shows as a category of its own.
        foreach (var top in _custom.Values.Where(e => ParentOf(e.Key) is null).OrderBy(e => CreationOrder(e.Key)))
        {
            keys.Add(top.Key);
            keys.AddRange(CustomChildren(top.Key));
        }

        return keys;
    }

    /// <summary>The user's settings (renames, own folders, own categories), built-in ones first, in <see cref="Keys"/> order.</summary>
    public IReadOnlyList<CategoryEntry> Names =>
        [.. Keys.Select(k => k.IsCustom ? _custom.GetValueOrDefault(k) : _builtIn.GetValueOrDefault(k)).OfType<CategoryEntry>()];

    /// <summary>The user's own categories and subcategories.</summary>
    public IReadOnlyList<CategoryEntry> Customs => [.. Keys.Where(k => k.IsCustom).Select(k => _custom[k])];

    public bool IsEmpty => _builtIn.Count == 0 && _custom.Count == 0;

    /// <summary>A built-in category that can be renamed, or one of the user's own that this catalog has.</summary>
    public bool Knows(CategoryKey key) => key.IsCustom ? _custom.ContainsKey(key) : IsRenamable(key);

    /// <summary>
    /// The category <paramref name="key"/> is a subcategory of, or null for a category: Hair → Create-a-Sim, and for
    /// the user's own, the parent they chose (when it is a category this catalog knows; otherwise a category of its own).
    /// </summary>
    public CategoryKey? ParentOf(CategoryKey key)
    {
        if (!key.IsCustom)
        {
            return key.IsSubcategory ? key.Parent : null;
        }

        return _custom.GetValueOrDefault(key)?.Parent is { } parent && IsTopLevel(parent) ? parent : null;
    }

    public bool IsSubcategory(CategoryKey key) => ParentOf(key) is not null;

    /// <summary>The category itself, or a subcategory's category.</summary>
    public CategoryKey TopOf(CategoryKey key) => ParentOf(key) ?? key;

    /// <summary>The subcategories of a category: built-in ones (Create-a-Sim's) first, then the user's.</summary>
    public IReadOnlyList<CategoryKey> ChildrenOf(CategoryKey key) =>
        [.. Renamable.Where(k => k.IsSubcategory && !key.IsCustom && k.Parent == key), .. CustomChildren(key)];

    private IEnumerable<CategoryKey> CustomChildren(CategoryKey parent) =>
        _custom.Values.Where(e => e.Parent == parent && IsTopLevel(parent)).OrderBy(e => CreationOrder(e.Key)).Select(e => e.Key);

    // Saved categories by id (the order they were made in), then new ones (negative ids until saved: -1, -2, …).
    private static long CreationOrder(CategoryKey key) => key.CustomId > 0 ? key.CustomId : (long.MaxValue / 2) - key.CustomId;

    private bool IsTopLevel(CategoryKey key) =>
        key.IsCustom ? _custom.TryGetValue(key, out var e) && e.Parent is null : IsRenamable(key) && !key.IsSubcategory;

    /// <summary>
    /// Where a file goes and how the library shows it: what the user assigned (when the category still exists), or what
    /// the classifier detected.
    /// </summary>
    public CategoryKey Resolve(CategoryKey? assigned, Category category, CasSubcategory? subcategory) =>
        assigned is { } key && Knows(key) ? key : CategoryKey.Of(category, subcategory);

    // ---- names (Feature C, and the user's own) ----

    /// <summary>The user's name for <paramref name="key"/>, or null when it has the built-in one. Always set for the user's own.</summary>
    public string? NameOf(CategoryKey key) => (key.IsCustom ? _custom : _builtIn).GetValueOrDefault(key)?.Name;

    /// <summary>The user's short name for a built-in category, or null when it has the built-in one.</summary>
    public string? ShortNameOf(Category category) => _builtIn.GetValueOrDefault(new CategoryKey(category))?.ShortName;

    public string? ShortNameOf(CategoryKey key) => (key.IsCustom ? _custom : _builtIn).GetValueOrDefault(key)?.ShortName;

    /// <summary>The colour family of one of the user's categories (a subcategory takes its category's), or null for built-ins.</summary>
    public string? ColorOf(CategoryKey key) =>
        TopOf(key) is { IsCustom: true } top ? _custom.GetValueOrDefault(top)?.Color ?? CategoryColors.Slate : null;

    /// <summary>The folder name for a built-in category: the user's name made folder-safe, or the built-in one.</summary>
    public string FolderOf(Category category) => FolderOrDefault(NameOf(new CategoryKey(category)), FolderNames.Of(category));

    /// <summary>The <c>{Cat}</c> prefix: the user's short name made folder-safe, or the built-in one.</summary>
    public string ShortFolderOf(Category category) => FolderOrDefault(ShortNameOf(category), FolderNames.ShortOf(category));

    public string FolderOf(CasSubcategory subcategory) =>
        FolderOrDefault(NameOf(new CategoryKey(Category.CreateASim, subcategory)), FolderNames.Of(subcategory));

    /// <summary>The folder name for any category or subcategory, built-in or the user's own.</summary>
    public string FolderOf(CategoryKey key) =>
        key.IsCustom ? FolderOrDefault(NameOf(key), UnnamedFolder)
        : key.Subcategory is { } sub ? FolderOf(sub)
        : FolderOf(key.Category);

    /// <summary>The <c>{Cat}</c> prefix of a category: its short name, else (for the user's own) its name.</summary>
    public string ShortFolderOf(CategoryKey key) =>
        key.IsCustom ? FolderOrDefault(ShortNameOf(key), FolderOf(key)) : ShortFolderOf(key.Category);

    /// <summary>What a folder template can say about a file of <paramref name="key"/>: its category's names and its subcategory's.</summary>
    public FolderValues ValuesFor(CategoryKey key, string? creator)
    {
        var top = TopOf(key);
        return new FolderValues(FolderOf(top), ShortFolderOf(top), IsSubcategory(key) ? FolderOf(key) : null, creator);
    }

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

        var isSub = IsSubcategory(key);
        var clash = Siblings(key).Any(other => Same(FolderOf(other), folder))
            || (!isSub && IsFlatFolder(folder, key, FolderOf))
            || (isSub && ParentOf(key) is { } parent && TopLevels.Any(t => t != parent && Same(FolderOf(t), $"{FolderOf(parent)}_{folder}")));
        return !clash ? null
            : isSub ? $"Another subcategory already uses the folder name “{folder}”."
            : $"Another category already uses the folder name “{folder}”.";
    }

    /// <summary>Why the short name of a built-in category can't be used, or null when it can (or isn't changed).</summary>
    public string? ShortNameProblem(Category category) => ShortNameProblem(new CategoryKey(category));

    /// <summary>Why the short name of a category can't be used, or null when it can (or isn't set).</summary>
    public string? ShortNameProblem(CategoryKey key)
    {
        // A category of the user's own without a short name uses its name for {Cat}, so that must be unique too.
        if (IsSubcategory(key) || (ShortNameOf(key) ?? (key.IsCustom ? NameOf(key) : null)) is not { } shortName)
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
        var clash = TopLevels.Where(k => k != key).Any(other => Same(ShortFolderOf(other), folder))
            || IsFlatFolder(folder, key, ShortFolderOf);
        return clash ? $"Another category already uses the short name “{folder}”." : null;
    }

    private IEnumerable<CategoryKey> TopLevels => Keys.Where(k => !IsSubcategory(k));

    private IEnumerable<CategoryKey> Siblings(CategoryKey key)
    {
        var parent = ParentOf(key);
        return Keys.Where(k => k != key && ParentOf(k) == parent);
    }

    // The built-in flat templates join a category and a subcategory with "_" ({Cat}_{Subcategory}: "CAS_Hair"). Another
    // category whose folder is such a pair would share it with that category's subcategory, so it counts as taken.
    private bool IsFlatFolder(string folder, CategoryKey key, Func<CategoryKey, string> categoryFolder) =>
        TopLevels.Where(t => t != key)
            .Any(t => ChildrenOf(t).Any(sub => Same($"{categoryFolder(t)}_{FolderOf(sub)}", folder)));

    // ---- own folders (Feature F) ----

    /// <summary>The folder under Mods the user chose for <paramref name="key"/> ("CC Hair"), or null: the template decides.</summary>
    public string? OwnFolderOf(CategoryKey key) => (key.IsCustom ? _custom : _builtIn).GetValueOrDefault(key)?.Folder;

    /// <summary>Whether any category has its own folder.</summary>
    public bool HasOwnFolders => _builtIn.Values.Concat(_custom.Values).Any(e => e.Folder is not null);

    /// <summary>
    /// Where a file of <paramref name="category"/> (and <paramref name="subcategory"/>) goes when the user chose a
    /// folder for it: the subcategory's own folder, else its category's. Null: the template decides.
    /// </summary>
    public OwnFolder? OwnFolderFor(Category category, CasSubcategory? subcategory) => OwnFolderFor(CategoryKey.Of(category, subcategory));

    /// <summary>Where a file of <paramref name="key"/> goes when the user chose a folder for it or its category.</summary>
    public OwnFolder? OwnFolderFor(CategoryKey key)
    {
        if (IsSubcategory(key) && OwnFolderOf(key) is { } subFolder)
        {
            return new OwnFolder(subFolder, IsSubcategory: true);
        }

        return OwnFolderOf(TopOf(key)) is { } folder ? new OwnFolder(folder, IsSubcategory: false) : null;
    }

    /// <summary>Every own folder, for "is this file already in its folder, or in a deeper one of another category?".</summary>
    public IReadOnlyList<string> OwnFolders => [.. _builtIn.Values.Concat(_custom.Values).Select(e => e.Folder).OfType<string>()];

    /// <summary>
    /// Why <paramref name="key"/>'s own folder can't be used, or null when it can (or it has none): a level that
    /// can't be a folder name, or a folder another category uses (the same one, inside it or around it). A
    /// subcategory may use a folder inside its own category's (Create-a-Sim → <c>CC</c>, Hair → <c>CC\Hair</c>).
    /// </summary>
    public string? FolderProblem(CategoryKey key)
    {
        if (OwnFolderOf(key) is not { } folder)
        {
            return null;
        }

        foreach (var level in folder.Split('\\'))
        {
            if (FolderNameSanitizer.Sanitize(level) != level)
            {
                return $"“{level}” can't be a folder name.";
            }
        }

        foreach (var other in Keys.Where(k => k != key))
        {
            if (OwnFolderOf(other) is not { } used)
            {
                continue;
            }

            var related = (ParentOf(key) == other && IsInside(folder, used)) || (ParentOf(other) == key && IsInside(used, folder));
            if (!related && (Same(folder, used) || IsInside(folder, used) || IsInside(used, folder)))
            {
                return Same(folder, used)
                    ? $"{FolderOf(other)} already uses Mods\\{used}."
                    : $"Mods\\{folder} and {FolderOf(other)}'s Mods\\{used} are inside one another.";
            }
        }

        return TemplateClash(key, folder);
    }

    // An own folder must not be where a folder template puts another category: its files would share that folder for
    // good. Checked: another category's top folder ({Category}, {Cat}), a flat {Cat}_{Subcategory} folder, and, inside
    // its own category's folders (template or own), a sibling subcategory's folder ("CC\Tops" for Hair when Create-a-Sim
    // goes to "CC"). Conservative: whether a template uses those tokens isn't known here.
    private string? TemplateClash(CategoryKey key, string folder)
    {
        var first = folder.Split('\\')[0];
        var top = TopOf(key);
        foreach (var other in TopLevels)
        {
            string[] names = [FolderOf(other), ShortFolderOf(other)];
            if (other != top && names.Any(n => Same(n, first)))
            {
                return $"Mods\\{first} is where organize puts {FolderOf(other)}.";
            }

            // CategoryKey is a struct: FirstOrDefault would give Unknown, not null, when nothing matches.
            if (ChildrenOf(other).Where(sub => sub != key && names.Any(n => Same($"{n}_{FolderOf(sub)}", first))).Select(k => (CategoryKey?)k).FirstOrDefault() is { } flat)
            {
                return $"Mods\\{first} is where the flat template puts {FolderOf(flat)}.";
            }
        }

        string[] places = [.. new[] { FolderOf(top), ShortFolderOf(top), OwnFolderOf(top) }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
        foreach (var sibling in ChildrenOf(top).Where(s => s != key && OwnFolderOf(s) is null))
        {
            foreach (var place in places)
            {
                var used = $"{place}\\{FolderOf(sibling)}";
                if (Same(folder, used) || IsInside(folder, used))
                {
                    return $"Mods\\{used} is where organize puts {FolderOf(sibling)}.";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Why <paramref name="key"/>'s own folder is too deep for the game, or null: a package more than
    /// <paramref name="maxDepth"/> folders below Mods isn't loaded (Resource.cfg).
    /// </summary>
    public string? FolderDepthProblem(CategoryKey key, int maxDepth)
    {
        var depth = OwnFolderOf(key)?.Split('\\').Length ?? 0;
        return depth > maxDepth
            ? $"Mods\\{OwnFolderOf(key)} is {depth} folders deep; your Resource.cfg lets the game load {maxDepth}."
            : null;
    }

    /// <summary>True when no name, short name or own folder has a problem: the catalog can be saved.</summary>
    public bool IsValid => Keys.All(k => NameProblem(k) is null && FolderProblem(k) is null && ShortNameProblem(k) is null);

    // ---- changes ----

    /// <summary>The user's settings for <paramref name="key"/> (all null when it has none), for <c>With(… with { … })</c>.</summary>
    public CategoryEntry EntryOf(CategoryKey key) =>
        (key.IsCustom ? _custom : _builtIn).GetValueOrDefault(key) ?? new CategoryEntry(key, null);

    /// <summary>The same catalog with <paramref name="name"/> set (a null or blank value resets that setting).</summary>
    public CategoryCatalog With(CategoryEntry name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new CategoryCatalog([.. All.Where(n => n.Key != name.Key), name]);
    }

    /// <summary>The same catalog without one of the user's categories and its subcategories.</summary>
    public CategoryCatalog Without(CategoryKey key) =>
        new([.. All.Where(n => n.Key != key && !(n.Key.IsCustom && n.Parent == key))]);

    private IEnumerable<CategoryEntry> All => _builtIn.Values.Concat(_custom.Values);

    // "CC\Hair" is inside "CC"; "CC Hair" is not.
    private static bool IsInside(string folder, string outer) =>
        folder.StartsWith(outer + '\\', StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string FolderOrDefault(string? name, string fallback) =>
        name is null ? fallback : FolderNameSanitizer.Sanitize(name) ?? fallback;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // "CC Hair/" or " CC/Hair " → "CC Hair", "CC\Hair": the folder under Mods, \ between levels, no empty levels.
    private static string? CleanFolder(string? folder)
    {
        var levels = (folder ?? "").Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return levels.Length == 0 ? null : string.Join('\\', levels);
    }
}
