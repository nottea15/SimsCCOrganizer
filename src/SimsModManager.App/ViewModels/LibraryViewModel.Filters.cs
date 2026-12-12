namespace SimsModManager.App.ViewModels;

/// <summary>
/// The header's filter chips: Category, Creator, Source and Status, each a drop-down of tick boxes. They narrow
/// whatever the sidebar shows (and the search), and each other; counts are over the whole library.
/// </summary>
public sealed partial class LibraryViewModel
{
    // The Status chip's keys.
    internal const string Enabled = "enabled", Disabled = "disabled", Problems = "problems", Duplicates = "duplicates",
        Locked = "locked", Merged = "merged", Recent = "recent";

    public FilterChipViewModel CategoryFilter => field ??= new FilterChipViewModel("Category", Refresh);

    public FilterChipViewModel CreatorFilter => field ??= new FilterChipViewModel("Creator", Refresh, hasSearch: true);

    public FilterChipViewModel SourceFilter => field ??= new FilterChipViewModel("Source", Refresh);

    public FilterChipViewModel StatusFilter => field ??= new FilterChipViewModel("Status", Refresh);

    /// <summary>The chips in the header's order.</summary>
    public IReadOnlyList<FilterChipViewModel> Chips => field ??= [CategoryFilter, CreatorFilter, SourceFilter, StatusFilter];

    /// <summary>Any chip has a tick: "Nothing matches" offers to clear them.</summary>
    public bool HasFilters => CategoryFilter.IsActive || CreatorFilter.IsActive || SourceFilter.IsActive || StatusFilter.IsActive;

    /// <summary>"Clear filters": every chip's ticks off.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ClearFilters()
    {
        foreach (var chip in (FilterChipViewModel[])[CategoryFilter, CreatorFilter, SourceFilter, StatusFilter])
        {
            if (chip.IsActive)
            {
                chip.Clear();
            }
        }
    }

    private bool PassesFilters(LibraryItem item)
    {
        var categories = CategoryFilter.Checked;
        if (categories.Count > 0 && !categories.Contains(item.Key.Code) && !categories.Contains(item.TopKey.Code))
        {
            return false;
        }

        if (CreatorFilter.Checked.Count > 0 && !CreatorFilter.Checked.Contains(item.Creator?.Key ?? ""))
        {
            return false;
        }

        if (SourceFilter.Checked.Count > 0 && !SourceFilter.Checked.Contains(item.Source ?? ""))
        {
            return false;
        }

        return StatusFilter.Checked.Count == 0 || StatusFilter.Checked.Any(status => HasStatus(item, status));
    }

    private bool HasStatus(LibraryItem item, string status) => status switch
    {
        Enabled => !item.IsDisabled,
        Disabled => item.IsDisabled,
        Problems => item.HasProblem,
        Duplicates => item.IsDuplicate,
        Locked => item.IsLocked,
        Merged => item.IsMerged,
        Recent => item.File.FirstSeenUtc > _recentSince,
        _ => true,
    };

    // The options and their counts, from every file in the library; ticks stay on options still there.
    private void BuildFilterOptions()
    {
        var labels = _all.Count > 0 ? _all[0].CategoryNames : CategoryLabels.Default;
        var keys = _all.GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.Count());
        var tops = _all.GroupBy(i => i.TopKey).ToDictionary(g => g.Key, g => g.Count());
        var categories = new List<(string, string, int, bool)>();
        foreach (var top in tops.Keys.OrderBy(k => labels.Catalog.IndexOf(k) is var at && at < 0 ? int.MaxValue : at))
        {
            categories.Add((top.Code, labels.Of(top), tops[top], false));
            categories.AddRange(keys.Keys.Where(k => k != top && labels.Catalog.TopOf(k) == top)
                .OrderBy(k => labels.Catalog.IndexOf(k))
                .Select(k => (k.Code, labels.Of(k), keys[k], true)));
        }

        CategoryFilter.SetOptions(categories);

        CreatorFilter.SetOptions(_all.GroupBy(i => i.Creator?.Key ?? "")
            .OrderBy(g => g.Key.Length == 0 ? 1 : 0)
            .ThenByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, g.Key.Length == 0 ? "Unknown creator" : LibraryQuery.CreatorName(g), g.Count(), false)));

        SourceFilter.SetOptions(_all.GroupBy(i => i.Source ?? "")
            .OrderBy(g => g.Key.Length == 0 ? 2 : g.Key == LibraryItem.ZipSource ? 1 : 0)
            .ThenByDescending(g => g.Count())
            .Select(g => (g.Key, g.Key.Length == 0 ? "Unknown" : g.Key, g.Count(), false)));

        (string Key, string Label)[] statuses =
            [(Enabled, "Enabled"), (Disabled, "Disabled"), (Problems, "Problems"), (Duplicates, "Duplicates"),
             (Locked, "Locked"), (Merged, "Merged"), (Recent, "Recently added")];
        StatusFilter.SetOptions(statuses
            .Select(s => (s.Key, s.Label, _all.Count(i => HasStatus(i, s.Key)), false)));
    }
}
