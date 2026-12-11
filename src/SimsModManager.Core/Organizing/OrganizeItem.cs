using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// One enabled file as organize sees it: its path relative to Mods, what it is, and the creator to sort it by
/// (<paramref name="Creator"/> is null unless the detector is confident or the user decided; suggestions don't count).
/// </summary>
public sealed record OrganizeItem(
    string RelativePath, FileKind Kind, FileClassification Classification, FileProblems Problems, string? Creator)
{
    /// <summary>The user locked the file, or the folder it is in: organize leaves it where it is.</summary>
    public bool Locked { get; init; }

    /// <summary>The category the user put the file in (Feature D), or null: the detected one.</summary>
    public CategoryKey? Assigned { get; init; }

    /// <summary>
    /// The enabled files of a library, with creators detected over all of them (disabled ones included, as the
    /// library does, so shared names and same-zip groups agree) using the user's saved rules. Only confident
    /// creators count: a file whose creator is a suggestion goes to "_Unknown Creator" rather than a guess.
    /// </summary>
    public static IReadOnlyList<OrganizeItem> FromLibrary(
        IReadOnlyList<IndexedFile> files, CreatorRuleSet rules, LockSet? locks = null, IReadOnlyDictionary<long, CategoryKey>? assignments = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        locks ??= LockSet.Empty;
        var creators = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(f.RelativePath, f.Zone))], rules);
        return
        [
            .. files.Select((f, i) => (File: f, Creator: creators[i] is { IsConfident: true } c ? c.Name : null))
                .Where(x => !x.File.Disabled)
                .Select(x => new OrganizeItem(x.File.RelativePath, x.File.Kind, x.File.Classification, x.File.Problems, x.Creator)
                {
                    Locked = locks.IsLocked(x.File.Id, x.File.RelativePath),
                    Assigned = assignments is not null && assignments.TryGetValue(x.File.Id, out var assigned) ? assigned : null,
                }),
        ];
    }
}
