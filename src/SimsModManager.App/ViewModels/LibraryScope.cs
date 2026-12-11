using SimsModManager.Core.Classification;

namespace SimsModManager.App.ViewModels;

public enum ScopeKind
{
    All,
    RecentlyAdded,
    Category,
    Subcategory,
    Creator,
    UnknownCreator,
    Problems,
    Duplicates,
    Disabled,

    /// <summary>Files locked on their own or with their folder: organize leaves them where they are.</summary>
    Locked,

    /// <summary>Not a filter: the Merged page (merged packages, with Unmerge).</summary>
    Merged,

    /// <summary>Not a filter: the History page, which replaces the library grid.</summary>
    History,
}

/// <summary>
/// What the library shows: everything, one category, one creator, the problem files… Picked in the sidebar or a
/// filter chip. A record, so two scopes for the same thing are equal and the sidebar can mark the active row.
/// </summary>
public sealed record LibraryScope(ScopeKind Kind, string Title, Category? Category = null, CasSubcategory? Subcategory = null, string? CreatorKey = null)
{
    public static LibraryScope All { get; } = new(ScopeKind.All, "All items");
    public static LibraryScope RecentlyAdded { get; } = new(ScopeKind.RecentlyAdded, "Recently added");
    public static LibraryScope UnknownCreator { get; } = new(ScopeKind.UnknownCreator, "Unknown creator");
    public static LibraryScope Problems { get; } = new(ScopeKind.Problems, "Problems");
    public static LibraryScope Duplicates { get; } = new(ScopeKind.Duplicates, "Duplicates");
    public static LibraryScope Disabled { get; } = new(ScopeKind.Disabled, "Disabled");
    public static LibraryScope Locked { get; } = new(ScopeKind.Locked, "Locked");
    public static LibraryScope Merged { get; } = new(ScopeKind.Merged, "Merged");
    public static LibraryScope History { get; } = new(ScopeKind.History, "History");

    /// <summary>Opens a page in place of the library grid (History, Duplicates, Problems, Merged) instead of filtering it.</summary>
    public bool IsPage => Kind is ScopeKind.History or ScopeKind.Duplicates or ScopeKind.Problems or ScopeKind.Merged;

    public static LibraryScope ForCategory(Category category, CategoryLabels? names = null) =>
        new(ScopeKind.Category, (names ?? CategoryLabels.Default).Category(category), category);

    public static LibraryScope ForSubcategory(CasSubcategory subcategory, CategoryLabels? names = null) =>
        new(ScopeKind.Subcategory, $"{(names ?? CategoryLabels.Default).Category(Core.Classification.Category.CreateASim)} › {(names ?? CategoryLabels.Default).Subcategory(subcategory)}",
            Core.Classification.Category.CreateASim, subcategory);

    public static LibraryScope ForCreator(string name, string key) => new(ScopeKind.Creator, name, CreatorKey: key);

    /// <summary>Does <paramref name="item"/> belong in this scope? "Recently added" means first seen after
    /// <paramref name="recentSince"/>.</summary>
    public bool Contains(LibraryItem item, DateTime recentSince) => Kind switch
    {
        ScopeKind.RecentlyAdded => item.File.FirstSeenUtc > recentSince,
        ScopeKind.Category => item.File.Classification.Category == Category,
        ScopeKind.Subcategory => item.File.Classification.Category == Category && item.File.Classification.CasSubcategory == Subcategory,
        ScopeKind.Creator => item.Creator?.Key == CreatorKey,
        ScopeKind.UnknownCreator => item.Creator is null,
        ScopeKind.Problems => item.HasProblem,
        ScopeKind.Duplicates => item.IsDuplicate,
        ScopeKind.Disabled => item.IsDisabled,
        ScopeKind.Locked => item.IsLocked,
        ScopeKind.History or ScopeKind.Merged => false,
        _ => true,
    };

    /// <summary>
    /// The same thing picked, whatever it is called now: after a rename the sidebar keeps the user on the renamed
    /// category, and takes its new title.
    /// </summary>
    public bool IsSameAs(LibraryScope other) =>
        other is not null && Kind == other.Kind && Category == other.Category && Subcategory == other.Subcategory
        && CreatorKey == other.CreatorKey;
}
