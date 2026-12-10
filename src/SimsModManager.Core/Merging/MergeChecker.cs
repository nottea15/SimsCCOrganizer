using SimsModManager.Core.Classification;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Merging;

/// <summary>
/// The pre-check of a merge (the dialog's checklist, and the merge's own first step): which selected files may go
/// in, and which resources they share. Reads only the packages' indexes, which is cheap.
/// </summary>
public static class MergeChecker
{
    private const FileProblems Damage = FileProblems.Corrupt | FileProblems.EmptyFile | FileProblems.Unreadable;

    public static async Task<MergeCheck> CheckAsync(
        GamePaths paths, IReadOnlyList<IndexedFile> selection, CollisionPolicy policy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(selection);
        var excluded = new List<MergeExclusion>();
        var candidates = new List<IndexedFile>();
        foreach (var file in selection.DistinctBy(f => f.Id).OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            if (Exclusion(file) is { } reason)
            {
                excluded.Add(new MergeExclusion(file, reason));
            }
            else
            {
                candidates.Add(file);
            }
        }

        // A file that went missing or can't be opened since the scan is left out with a reason, never an error: one
        // bad file mustn't stop the check (CLAUDE.md rule 5).
        var keys = new Dictionary<long, IReadOnlyList<Tgi>>();
        var readable = new List<IndexedFile>();
        foreach (var file in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                keys[file.Id] = await ReadKeysAsync(Path.Combine(paths.Mods, file.RelativePath), ct).ConfigureAwait(false);
                readable.Add(file);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                excluded.Add(new MergeExclusion(file, MergeExclusionReason.CantRead));
            }
        }

        candidates = readable;

        var collisions = candidates
            .SelectMany(f => keys[f.Id].Where(Counts).Select(k => (Key: k, File: f)))
            .GroupBy(x => x.Key)
            .Where(g => g.Count() > 1)
            .Select(g => new MergeCollision(g.Key, [.. g.Select(x => x.File)], Newest(g.Select(x => x.File))))
            .OrderBy(c => c.Files[0].RelativePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Key.Type).ThenBy(c => c.Key.Instance)
            .ToList();

        var included = candidates;
        if (policy == CollisionPolicy.LeaveOut)
        {
            var sharing = collisions.SelectMany(c => c.Files).Select(f => f.Id).ToHashSet();
            excluded.AddRange(candidates.Where(f => sharing.Contains(f.Id)).Select(f => new MergeExclusion(f, MergeExclusionReason.SharesResources)));
            included = [.. candidates.Where(f => !sharing.Contains(f.Id))];
        }

        return new MergeCheck(included, excluded, collisions, policy, included.ToDictionary(f => f.Id, f => keys[f.Id]));
    }

    /// <summary>Resources a merge copies: all but Sims 4 Studio's merge manifest, which describes the file it was
    /// written into and would be wrong (and shared by every merged package) in ours.</summary>
    internal static bool Counts(Tgi key) => key.Type != ResourceTypes.S4sMergedPackageManifest;

    private static MergeExclusionReason? Exclusion(IndexedFile file)
    {
        if (file.Kind == FileKind.Script || file.Classification.Category == Category.ScriptMod)
        {
            return MergeExclusionReason.Script;
        }

        if ((file.Problems & Damage) != 0 || file.Classification.Category == Category.Corrupt)
        {
            return MergeExclusionReason.Damaged;
        }

        if (file.Kind != FileKind.Package || file.Classification.Category is not (Category.CreateASim or Category.BuildBuy or Category.Tuning))
        {
            return MergeExclusionReason.NotCasOrBuildBuy;
        }

        if (file.Classification.Category == Category.Tuning)
        {
            return MergeExclusionReason.Tuning;
        }

        return file.Disabled ? MergeExclusionReason.Disabled : null;
    }

    /// <summary>The copy a <see cref="CollisionPolicy.NewerWins"/> merge keeps: newest file date, then the later path.</summary>
    private static IndexedFile Newest(IEnumerable<IndexedFile> files) =>
        files.OrderByDescending(f => f.LastWriteUtc).ThenByDescending(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).First();

    private static async Task<IReadOnlyList<Tgi>> ReadKeysAsync(string path, CancellationToken ct)
    {
        var opened = await PackageFile.OpenReadAsync(path, ct).ConfigureAwait(false);
        await using (opened.ConfigureAwait(false))
        {
            var package = opened.Package;
            var keys = await package.GetKeysAsync(cancellationToken: ct).ConfigureAwait(false);
            return [.. keys.Select(k => new Tgi((uint)k.Type, k.Group, k.FullInstance))];
        }
    }
}
