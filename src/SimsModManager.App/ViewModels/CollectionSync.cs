using System.Collections.ObjectModel;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Updates a bound collection in place instead of replacing it. A list given a new collection throws away the
/// controls of every row it shows and builds them again; this way rows that stay keep their controls, and only the
/// ones added get new ones.
/// </summary>
internal static class CollectionSync
{
    /// <summary>
    /// Makes <paramref name="target"/> hold exactly <paramref name="desired"/>, in that order, with few changes:
    /// removals, then moves and inserts. Items are matched by reference.
    /// </summary>
    public static void SyncTo<T>(this ObservableCollection<T> target, IReadOnlyList<T> desired) where T : class
    {
        var wanted = new HashSet<T>(desired, ReferenceEqualityComparer.Instance);
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < desired.Count; i++)
        {
            if (i < target.Count && ReferenceEquals(target[i], desired[i]))
            {
                continue;
            }

            var at = IndexOf(target, desired[i], i + 1);
            if (at >= 0)
            {
                target.Move(at, i);
            }
            else
            {
                target.Insert(i, desired[i]);
            }
        }
    }

    /// <summary>
    /// How many single edits <see cref="SyncTo"/> would need at most: removals, inserts, and kept items that change
    /// place (all kept items minus the longest run that keeps its order). Callers replace the list when this is large.
    /// </summary>
    public static int EditCount<T>(IReadOnlyList<T> current, IReadOnlyList<T> desired) where T : class
    {
        var oldIndex = new Dictionary<T, int>(current.Count, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < current.Count; i++)
        {
            oldIndex.TryAdd(current[i], i);
        }

        // Longest increasing subsequence of the kept items' old positions (patience sorting, n log n).
        var tails = new List<int>();
        var kept = 0;
        foreach (var item in desired)
        {
            if (!oldIndex.TryGetValue(item, out var at))
            {
                continue;
            }

            kept++;
            var slot = tails.BinarySearch(at);
            slot = slot < 0 ? ~slot : slot;
            if (slot == tails.Count)
            {
                tails.Add(at);
            }
            else
            {
                tails[slot] = at;
            }
        }

        return (current.Count - kept) + (desired.Count - kept) + (kept - tails.Count);
    }

    private static int IndexOf<T>(ObservableCollection<T> items, T item, int from) where T : class
    {
        for (var i = from; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], item))
            {
                return i;
            }
        }

        return -1;
    }
}
