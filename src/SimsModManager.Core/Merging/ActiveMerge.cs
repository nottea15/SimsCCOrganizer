using SimsModManager.Core.Data;
using SimsModManager.Core.Game;

namespace SimsModManager.Core.Merging;

/// <summary>
/// A merge whose merged file is in the library now (<paramref name="File"/>). <paramref name="Changed"/>: it was
/// found at its own path but with another hash, so it changed since the merge (re-saved by a tool?); unmerging
/// still restores the originals as they were.
/// </summary>
public sealed record ActiveMerge(MergeRecord Record, IndexedFile File, bool Changed)
{
    /// <summary>
    /// The merges whose file is in <paramref name="library"/>. Every merge first looks for its exact bytes (anywhere:
    /// the file may have been moved or disabled since); only the merges still unmatched then look at the very path
    /// they wrote, for an edited file. Never by name alone: two merges in different folders often share the
    /// suggested name, and Unmerge must never take one merge's file for another's. Each file belongs to one merge,
    /// the newest that matches it.
    /// </summary>
    public static IReadOnlyList<ActiveMerge> Find(IReadOnlyList<MergeRecord> merges, IReadOnlyList<IndexedFile> library)
    {
        ArgumentNullException.ThrowIfNull(merges);
        ArgumentNullException.ThrowIfNull(library);
        var byHash = library.Where(f => f.ContentHash is not null).ToLookup(f => f.ContentHash, StringComparer.Ordinal);
        var byPath = library.ToLookup(f => IdentityKey.Of(f.RelativePath), StringComparer.Ordinal);
        var newestFirst = merges.OrderByDescending(m => m.CreatedUtc).ThenByDescending(m => m.Id).ToList();
        var claimed = new HashSet<long>();
        var found = new Dictionary<long, ActiveMerge>();

        foreach (var merge in newestFirst)
        {
            if (byHash[merge.MergedHash].FirstOrDefault(f => !claimed.Contains(f.Id)) is { } exact && claimed.Add(exact.Id))
            {
                found[merge.Id] = new ActiveMerge(merge, exact, Changed: false);
            }
        }

        foreach (var merge in newestFirst.Where(m => !found.ContainsKey(m.Id)))
        {
            if (GamePaths.TrySplitIndexed(merge.MergedPath, out var inMods, out _)
                && byPath[IdentityKey.Of(inMods)].FirstOrDefault(f => !claimed.Contains(f.Id)) is { } edited
                && claimed.Add(edited.Id))
            {
                found[merge.Id] = new ActiveMerge(merge, edited, Changed: true);
            }
        }

        return [.. newestFirst.Where(m => found.ContainsKey(m.Id)).Select(m => found[m.Id])];
    }
}
