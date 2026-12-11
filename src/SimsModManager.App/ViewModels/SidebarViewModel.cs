using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The left pane: All items, categories (Create-a-Sim with its subcategories), creators, and Problems /
/// Duplicates / Disabled, each with a count, then History. Selecting a row raises <see cref="ScopeSelected"/>; the shell passes the scope to
/// the library. The top-bar filter chips show the same rows in their drop-downs.
/// </summary>
public sealed partial class SidebarViewModel : ViewModelBase
{
    /// <summary>Creators shown before "See all".</summary>
    public const int TopCreators = 8;

    private IReadOnlyList<NavEntry> _allCreators = [];

    // The row lists are edited in place, and rows that stay keep their objects (with a new count): a reload after
    // each file operation then rebuilds no sidebar controls unless rows come or go.
    private readonly ObservableCollection<NavEntry> _top = [];
    private readonly ObservableCollection<NavEntry> _categories = [];
    private readonly ObservableCollection<NavEntry> _creators = [];
    private readonly ObservableCollection<NavEntry> _statuses = [];

    public event EventHandler<LibraryScope>? ScopeSelected;

    /// <summary>The pencil on a category row (that category), or "Manage categories…" (null): open the Categories screen.</summary>
    public event EventHandler<CategoryKey?>? CategoriesRequested;

    [RelayCommand]
    private void ManageCategories() => CategoriesRequested?.Invoke(this, null);

    public IReadOnlyList<NavEntry> Top => _top;

    /// <summary>The "All items" row, which the filter chips offer as their way back.</summary>
    public NavEntry? AllItemsEntry => Top.Count > 0 ? Top[0] : null;

    public IReadOnlyList<NavEntry> Categories => _categories;

    public IReadOnlyList<NavEntry> Creators => _creators;

    public IReadOnlyList<NavEntry> Statuses => _statuses;

    /// <summary>Rows that open a page rather than filter the library: History.</summary>
    public IReadOnlyList<NavEntry> Pages { get; } = [new(NavKind.Page, LibraryScope.History, "History", 0)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreatorsActionText))]
    public partial bool ShowAllCreators { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreatorsActionText), nameof(HasMoreCreators))]
    public partial int CreatorCount { get; private set; }

    public bool HasMoreCreators => CreatorCount > TopCreators;

    public string CreatorsActionText => !HasMoreCreators ? "" : ShowAllCreators ? "Show fewer" : $"{CreatorCount:N0} · See all";

    /// <summary>Every creator, for the Creator chip's drop-down.</summary>
    public IReadOnlyList<NavEntry> AllCreators => _allCreators;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CategoryChipText), nameof(IsCategoryFiltered), nameof(CreatorChipText),
        nameof(IsCreatorFiltered), nameof(StatusChipText), nameof(IsStatusFiltered))]
    public partial LibraryScope ActiveScope { get; private set; } = LibraryScope.All;

    public bool IsCategoryFiltered => ActiveScope.Kind is ScopeKind.Category or ScopeKind.Subcategory;
    public string CategoryChipText => IsCategoryFiltered ? $"Category: {Short(ActiveScope.Title)}" : "Category";

    public bool IsCreatorFiltered => ActiveScope.Kind is ScopeKind.Creator or ScopeKind.UnknownCreator;
    public string CreatorChipText => IsCreatorFiltered ? $"Creator: {ActiveScope.Title}" : "Creator";

    public bool IsStatusFiltered => ActiveScope.Kind is ScopeKind.Problems or ScopeKind.Duplicates or ScopeKind.Disabled or ScopeKind.Locked or ScopeKind.RecentlyAdded;
    public string StatusChipText => IsStatusFiltered ? $"Status: {ActiveScope.Title}" : "Status";

    /// <summary>Rebuilds every row and count from the loaded items. The selected scope survives if it still has items.</summary>
    // duplicateGroups: how many groups the Duplicates page shows; without it, the number of duplicate files.
    // problemFiles: the files the Problems page lists (conflicts included); without it, files with a problem flag.
    // mergedPackages: how many merged packages the Merged page lists.
    public void Load(IReadOnlyList<LibraryItem> items, DateTime recentSince, int? duplicateGroups = null, int? problemFiles = null, int mergedPackages = 0)
    {
        var previous = new Dictionary<(NavKind, LibraryScope), NavEntry>();
        foreach (var entry in Top.Concat(Categories).Concat(_allCreators).Concat(Statuses))
        {
            previous.TryAdd((entry.Kind, entry.Scope), entry);
        }

        // The row from the last load if it shows the same thing, with the new count; otherwise a new row.
        NavEntry Entry(NavKind kind, LibraryScope scope, string label, int count, NavEntry? parent = null)
        {
            if (previous.Remove((kind, scope), out var entry) && entry.Label == label && entry.Parent == parent)
            {
                entry.Count = count;
                return entry;
            }

            return new NavEntry(kind, scope, label, count, parent);
        }

        var hadTop = AllItemsEntry;
        _top.SyncTo(
        [
            Entry(NavKind.Plain, LibraryScope.All, "All items", items.Count),
            Entry(NavKind.Plain, LibraryScope.RecentlyAdded, "Recently added", items.Count(i => LibraryScope.RecentlyAdded.Contains(i, recentSince))),
        ]);
        if (hadTop != AllItemsEntry)
        {
            OnPropertyChanged(nameof(AllItemsEntry));
        }

        var names = items.Count > 0 ? items[0].CategoryNames : CategoryLabels.Default;
        var categories = new List<NavEntry>();
        // Built-in categories in their usual order, then the user's own (Feature D), each by the category the file is
        // shown in: what the user chose, else what was detected.
        var byTop = items.GroupBy(i => i.TopKey).ToDictionary(g => g.Key, g => g.ToList());
        var tops = Labels.CategoryOrder.Select(c => new CategoryKey(c))
            .Concat(names.Catalog.Keys.Where(k => k.IsCustom && !names.Catalog.IsSubcategory(k)));
        foreach (var top in tops)
        {
            if (!byTop.TryGetValue(top, out var inCategory))
            {
                continue;
            }

            var parent = Entry(NavKind.Category, LibraryScope.ForKey(top, names), names.Of(top), inCategory.Count);
            parent.Swatch = CategoryStyle.Swatch(top, names.Catalog);
            categories.Add(parent);

            // Subcategories, biggest first, as in the mockup ("Hair 1,904, Tops 1,486, …"). Files right in a category
            // that has subcategories of the user's own (Build/Buy) count for the category only.
            var children = inCategory
                .Where(i => i.Key != top)
                .GroupBy(i => i.Key)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => names.Catalog.IndexOf(g.Key))
                .Select(g => Entry(NavKind.Subcategory, LibraryScope.ForKey(g.Key, names), names.Of(g.Key), g.Count(), parent))
                .ToList();
            parent.HasChildren = children.Count > 0;
            categories.AddRange(children);
        }

        _categories.SyncTo(categories);

        var creators = items
            .Where(i => i.Creator is not null)
            .GroupBy(i => i.Creator?.Key ?? "")
            .Select(g => Entry(NavKind.Creator, LibraryScope.ForCreator(LibraryQuery.CreatorName(g), g.Key), LibraryQuery.CreatorName(g), g.Count()))
            .OrderByDescending(e => e.Count)
            .ThenBy(e => e.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var unknown = items.Count(i => i.Creator is null);
        if (unknown > 0)
        {
            creators.Add(Entry(NavKind.UnknownCreator, LibraryScope.UnknownCreator, "Unknown creator", unknown));
        }

        _allCreators = creators;
        CreatorCount = creators.Count(c => c.Kind == NavKind.Creator);
        OnPropertyChanged(nameof(AllCreators));
        UpdateVisibleCreators();

        _statuses.SyncTo(
        [
            Entry(NavKind.Warning, LibraryScope.Problems, "Problems", problemFiles ?? items.Count(i => i.HasProblem)),
            Entry(NavKind.Status, LibraryScope.Duplicates, "Duplicates", duplicateGroups ?? items.Count(i => i.IsDuplicate)),
            Entry(NavKind.Status, LibraryScope.Disabled, "Disabled", items.Count(i => i.IsDisabled)),
            Entry(NavKind.Locked, LibraryScope.Locked, "Locked", items.Count(i => i.IsLocked)),
            Entry(NavKind.Status, LibraryScope.Merged, "Merged", mergedPackages),
        ]);

        foreach (var entry in AllEntries())
        {
            entry.OnSelect = Select;
            entry.OnToggle = ToggleExpanded;
            entry.OnEdit = e => CategoriesRequested?.Invoke(this, e.EditKey);
        }

        // Keep the user's place after a rescan, unless what they were looking at is gone.
        var keep = AllEntries().FirstOrDefault(e => e.Scope.IsSameAs(ActiveScope) && (e.Count > 0 || e.Scope.IsPage));
        MarkActive(keep?.Scope ?? LibraryScope.All);
    }

    /// <summary>Changes one row's count in place (the Locked row after a lock or unlock).</summary>
    public void UpdateCount(LibraryScope scope, int count)
    {
        if (AllEntries().FirstOrDefault(e => e.Scope == scope) is { } entry)
        {
            entry.Count = count;
        }
    }

    /// <summary>Opens a row as if it was clicked (the Problems page's "Open Duplicates" link).</summary>
    public void Open(LibraryScope scope)
    {
        if (AllEntries().FirstOrDefault(e => e.Scope == scope) is { } entry)
        {
            Select(entry);
        }
    }

    private void Select(NavEntry entry)
    {
        MarkActive(entry.Scope);
        ScopeSelected?.Invoke(this, entry.Scope);
    }

    private void ToggleExpanded(NavEntry entry)
    {
        entry.IsExpanded = !entry.IsExpanded;
        foreach (var child in Categories.Where(c => c.Parent == entry))
        {
            child.ParentToggled();
        }
    }

    [RelayCommand]
    private void ToggleAllCreators() => ShowAllCreators = !ShowAllCreators;

    partial void OnShowAllCreatorsChanged(bool value) => UpdateVisibleCreators();

    /// <summary>Highlights the scope's row (if it has one) and updates the chips.</summary>
    private void MarkActive(LibraryScope scope)
    {
        ActiveScope = scope;
        foreach (var entry in AllEntries())
        {
            entry.IsActive = entry.Scope == scope;
        }
    }

    private void UpdateVisibleCreators()
    {
        // The top creators, plus "Unknown creator" always: it's the list someone sorting their CC needs most.
        _creators.SyncTo(ShowAllCreators
            ? _allCreators
            : [.. _allCreators.Where(c => c.Kind == NavKind.Creator).Take(TopCreators), .. _allCreators.Where(c => c.Kind == NavKind.UnknownCreator)]);
    }

    private IEnumerable<NavEntry> AllEntries() => Top.Concat(Categories).Concat(_allCreators).Concat(Statuses).Concat(Pages);

    // "Create-a-Sim › Hair" → "Hair": the chip has little room.
    private static string Short(string title) => title[(title.LastIndexOf('›') + 1)..].Trim();
}
