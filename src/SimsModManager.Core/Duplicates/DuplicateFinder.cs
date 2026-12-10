using SimsModManager.Core.Data;

namespace SimsModManager.Core.Duplicates;

/// <summary>
/// Builds the Duplicates screen's sets from the index's two kinds of groups: identical files (same hash) and packages
/// with the same resources (<see cref="FileRepository.GetSameResourceGroupsAsync"/>). A file belongs to one set only:
/// when an exact copy is also another version of something, it shows in the version set, where the user decides.
/// </summary>
public static class DuplicateFinder
{
    public static IReadOnlyList<DuplicateSet> Build(
        IReadOnlyList<LibraryDuplicateGroup> identical, IReadOnlyList<IReadOnlyList<IndexedFile>> sameResources)
    {
        var versions = sameResources
            .Where(g => g.Count > 1 && g.Select(f => f.ContentHash).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => new DuplicateSet(DuplicateKind.OtherVersion, [.. g.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)]))
            .OrderByDescending(s => s.Files.Sum(f => f.SizeBytes))
            .ToList();

        var inVersionSet = versions.SelectMany(s => s.Files).Select(f => f.Id).ToHashSet();
        var exact = identical
            .Select(g => g.Files.Where(f => !inVersionSet.Contains(f.Id)).ToList())
            .Where(files => files.Count > 1)
            .Select(files => new DuplicateSet(DuplicateKind.ExactCopy, files))
            .OrderByDescending(s => s.ReclaimableBytes);

        return [.. exact, .. versions];
    }
}
