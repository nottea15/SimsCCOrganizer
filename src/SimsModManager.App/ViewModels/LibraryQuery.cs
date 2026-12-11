using SimsModManager.Core.Classification;

namespace SimsModManager.App.ViewModels;

public enum GroupBy
{
    Creator,
    Category,
    Folder,
}

public enum SortOrder
{
    DateAdded,
    Name,
    Size,
    DateModified,
}

/// <summary>A section of the library grid: a creator, a category or a folder, with its items in display order.</summary>
public sealed record LibraryGroup(string Key, string Title, GroupBy Kind, IReadOnlyList<LibraryItem> Items);

/// <summary>
/// Filtering, grouping and sorting, as pure functions over the loaded items. Everything runs in memory: 20k items
/// filter in a few milliseconds, so each keystroke can re-run it without a database round-trip.
/// </summary>
public static class LibraryQuery
{
    /// <summary>How long after a scan a file still counts as recently added.</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromDays(30);

    /// <summary>
    /// The cut-off for "Recently added": files first seen in a later scan than the library's very first one, and
    /// within <see cref="RecentWindow"/>. Without the first condition, everything would be "recent" after the first scan.
    /// </summary>
    public static DateTime RecentSince(IReadOnlyCollection<LibraryItem> items, DateTimeOffset now)
    {
        if (items.Count == 0)
        {
            return DateTime.MaxValue;
        }

        // A scan takes a while, and each file's first-seen time is when the scan started, so one minute of slack
        // keeps the whole first scan out.
        var firstScan = items.Min(i => i.File.FirstSeenUtc).AddMinutes(1);
        var windowStart = now.UtcDateTime - RecentWindow;
        return firstScan > windowStart ? firstScan : windowStart;
    }

    /// <summary>Items in <paramref name="scope"/> whose name, path or creator contains every word of <paramref name="search"/>.</summary>
    public static List<LibraryItem> Filter(IEnumerable<LibraryItem> items, LibraryScope scope, string search, DateTime recentSince)
    {
        var words = search.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. items.Where(i => scope.Contains(i, recentSince) && words.All(w => i.SearchKey.Contains(w, StringComparison.Ordinal)))];
    }

    public static IReadOnlyList<LibraryGroup> Group(IEnumerable<LibraryItem> items, GroupBy groupBy, SortOrder sort) => groupBy switch
    {
        GroupBy.Category => [.. items
            .GroupBy(i => i.Key)
            .OrderBy(g => Order(g.First()))
            .Select(g => new LibraryGroup(
                g.Key.Code,
                g.First().CategoryNames.Path(g.Key),
                GroupBy.Category,
                Sort(g, sort)))],

        GroupBy.Folder => [.. items
            .GroupBy(i => i.Folder, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key.Length == 0 ? 0 : 1) // files directly in Mods first
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LibraryGroup(g.Key.ToUpperInvariant(), g.Key.Length == 0 ? "Mods" : @"Mods\" + g.Key, GroupBy.Folder, Sort(g, sort)))],

        _ => [.. items
            .GroupBy(i => i.Creator?.Key ?? "")
            .OrderBy(g => g.Key.Length == 0 ? 1 : 0) // unknown creator last
            .ThenByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new LibraryGroup(g.Key, g.Key.Length == 0 ? "Unknown creator" : CreatorName(g), GroupBy.Creator, Sort(g, sort)))],
    };

    public static List<LibraryItem> Sort(IEnumerable<LibraryItem> items, SortOrder sort) => sort switch
    {
        SortOrder.Name => [.. items.OrderBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Id)],
        SortOrder.Size => [.. items.OrderByDescending(i => i.File.SizeBytes).ThenBy(i => i.Id)],
        SortOrder.DateModified => [.. items.OrderByDescending(i => i.File.LastWriteUtc).ThenBy(i => i.Id)],
        _ => [.. items.OrderByDescending(i => i.File.FirstSeenUtc).ThenByDescending(i => i.File.LastWriteUtc).ThenBy(i => i.Id)],
    };

    /// <summary>The spelling most of the creator's files use ("simsTrouble" beats one "SIMSTROUBLE").</summary>
    public static string CreatorName(IEnumerable<LibraryItem> items) =>
        items.Select(i => i.Creator?.Name ?? "")
            .GroupBy(n => n, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .First().Key;

    // Built-in categories in the sidebar's order, then the user's own; within one, as the Categories screen lists them.
    private static (int, int) Order(LibraryItem item)
    {
        var catalog = item.CategoryNames.Catalog;
        var top = item.TopKey;
        var topOrder = top.IsCustom ? Labels.CategoryOrder.Count + catalog.IndexOf(top) : IndexOf(top.Category);
        return (topOrder, catalog.IndexOf(item.Key));
    }

    private static int IndexOf(Category category)
    {
        for (var i = 0; i < Labels.CategoryOrder.Count; i++)
        {
            if (Labels.CategoryOrder[i] == category)
            {
                return i;
            }
        }

        return int.MaxValue;
    }
}
