using System.Globalization;
using System.IO.Compression;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Merging;

/// <summary>
/// Takes a merge apart from its archive: the originals are unzipped into a new folder of the merge's own
/// (restore-&lt;id&gt;\) and each is hash-checked against what was merged; only if all of them match does one journal batch
/// move them back to where they were and the merged file to the trash. Undo of that batch makes the merge whole again.
/// Each attempt unzips into its own new folder and never opens an existing file for writing, so files an earlier
/// unmerge left there (put back by its undo, or by a roll back) are never overwritten.
/// </summary>
public sealed class Unmerger(OperationJournal journal, LibraryIndexer indexer)
{
    internal const string RestoreFolderPrefix = "restore-";

    /// <exception cref="OperationRefusedException">The archive is missing or doesn't match; nothing in Mods changed.</exception>
    public async Task<OperationResult> UnmergeAsync(
        LibraryInfo library, ActiveMerge merge, IProgress<MergeProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(merge);
        var paths = new GamePaths(library.RootPath);
        var folder = Path.Combine(journal.MergeRoot, merge.Record.Key);
        var zipPath = Path.Combine(folder, MergeManifest.ArchiveName);
        var originals = merge.Record.Files;
        if (originals.Count == 0 || !File.Exists(zipPath))
        {
            throw new OperationRefusedException("The archive of this merge is missing, so it can't be taken apart. Undo in History still works while the originals are in the trash.");
        }

        // Asked before unzipping, so nothing is written for a batch that can't run.
        await journal.EnsureCanStartAsync(library, ct).ConfigureAwait(false);
        Merger.CheckSpace(journal.MergeRoot, originals.Sum(o => o.SizeBytes));

        var restore = Path.Combine(folder, RestoreFolderPrefix + Guid.NewGuid().ToString("N"));
        var problems = await ExtractAsync(zipPath, originals, restore, progress, ct).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            throw new OperationRefusedException(["The archive doesn't match what was merged, so nothing was changed.", .. problems]);
        }

        // Back where they were (in Mods_Disabled when the merged file was disabled: unmerging doesn't turn things on).
        // A name taken since (re-downloaded?) gets " (2)": nothing is overwritten.
        var folders = FolderSteps.OnDisk(paths);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moves = new List<PlannedStep>();
        foreach (var original in originals)
        {
            var home = merge.File.Disabled && GamePaths.TrySplitIndexed(original.RelativePath, out var inMods, out _)
                ? GamePaths.RootRelative(inMods, disabled: true)
                : original.RelativePath;
            var target = OperationPlanner.FreeName(paths, home, taken);
            folders.Ensure(Path.GetDirectoryName(target));
            moves.Add(new PlannedStep(StepAction.Move, RestorePath(restore, original.RelativePath), target));
        }

        var merged = GamePaths.RootRelative(merge.File.RelativePath, merge.File.Disabled);
        var plan = new OperationPlan(
            OperationKind.Unmerge,
            string.Create(CultureInfo.InvariantCulture, $"Unmerged {Path.GetFileName(merged)} into {originals.Count:N0} packages"),
            [.. folders.Steps, .. moves, new PlannedStep(StepAction.Trash, merged)]);

        progress?.Report(new MergeProgress(MergeStage.MovingFiles, 0, plan.FileCount));
        var result = await journal.RunAsync(library, plan, new Progress<OperationProgress>(p => progress?.Report(new MergeProgress(MergeStage.MovingFiles, p.Done, p.Total))), ct).ConfigureAwait(false);
        if (result.Status == OperationStatus.Done)
        {
            // The originals' rows come back with the move; a scan picks up any that got a new name.
            await indexer.IndexAsync(paths, ct: ct).ConfigureAwait(false);
            progress?.Report(new MergeProgress(MergeStage.Done, plan.FileCount, plan.FileCount));
        }

        return result;
    }

    internal static string RestorePath(string restoreFolder, string rootRelative) =>
        Path.Combine(restoreFolder, rootRelative.Replace('/', '\\'));

    /// <summary>Unzips each original and checks its hash; the problems found (none when all is well).</summary>
    private static async Task<IReadOnlyList<string>> ExtractAsync(
        string zipPath, IReadOnlyList<MergeFileRecord> originals, string restore, IProgress<MergeProgress>? progress, CancellationToken ct)
    {
        var problems = new List<string>();
        var restoreFull = Path.GetFullPath(restore) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        for (var i = 0; i < originals.Count; i++)
        {
            var original = originals[i];
            var destination = Path.GetFullPath(RestorePath(restore, original.RelativePath));

            // The path comes from our own database, but it's checked like any path built from data.
            if (!destination.StartsWith(restoreFull, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"\"{original.RelativePath}\" isn't a path inside the Sims 4 folder.");
                continue;
            }

            if (archive.GetEntry(Merger.EntryName(original.RelativePath)) is not { } entry)
            {
                problems.Add($"\"{original.RelativePath}\" is missing from the archive.");
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? restore);
            var input = entry.Open();
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                await using (output.ConfigureAwait(false))
                {
                    await input.CopyToAsync(output, ct).ConfigureAwait(false);
                }
            }

            if (await ContentHasher.HashFileAsync(destination, ct).ConfigureAwait(false) != original.ContentHash)
            {
                problems.Add($"\"{original.RelativePath}\" in the archive isn't the same as the original.");
            }

            progress?.Report(new MergeProgress(MergeStage.ZippingOriginals, i + 1, originals.Count));
        }

        return problems;
    }
}
