using SimsModManager.Core.Data;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Problems;

/// <summary>
/// Packages that override each other: the same files share one or more resources (<paramref name="Keys"/>), and the
/// game uses only one copy of each. The Problems screen shows one row per group instead of one per resource.
/// </summary>
public sealed record ConflictGroup(IReadOnlyList<IndexedFile> Files, IReadOnlyList<Tgi> Keys)
{
    /// <summary>How "Not a problem" remembers the group: the files' names, so a move or a reorganize doesn't undo it.</summary>
    public string NamesKey => KeyOf(Files.Select(f => Path.GetFileName(f.RelativePath)));

    public static string KeyOf(IEnumerable<string> fileNames) =>
        string.Join('|', fileNames.Select(IdentityKey.Of).Order(StringComparer.Ordinal));

    /// <summary>One row per set of files, most shared resources first.</summary>
    public static IReadOnlyList<ConflictGroup> FromConflicts(IReadOnlyList<LibraryConflict> conflicts) =>
        [.. conflicts
            .GroupBy(c => string.Join(',', c.Files.Select(f => f.Id).Order()), StringComparer.Ordinal)
            .Select(g => new ConflictGroup(g.First().Files, [.. g.Select(c => c.Key)]))
            .OrderByDescending(g => g.Keys.Count)
            .ThenBy(g => g.Files[0].RelativePath, StringComparer.OrdinalIgnoreCase)];
}
