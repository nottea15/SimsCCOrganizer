using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using LlamaLogic.Packages;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;
using CompressionMode = LlamaLogic.Packages.CompressionMode;

namespace SimsModManager.Core.Merging;

/// <summary>
/// Combines checked packages into one. Everything is built in the merge's own folder under the app's merges folder
/// first: the originals zipped (and the zip read back and hash-checked), the merged package, a manifest. Only then
/// does one journal batch change Mods: the merged file moves in, the originals go to the trash. Undo of that batch
/// puts everything back exactly; Unmerge works from the zip even after the trash is emptied.
/// Nothing here deletes a file: a merge that stops before its batch leaves only its own folder in the app's data.
/// </summary>
public sealed class Merger(OperationJournal journal, MergeRepository merges, LibraryIndexer indexer, TimeProvider time)
{
    internal const string StagedPackageName = "merged.package";

    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <exception cref="OperationRefusedException">The merge can't start; nothing in Mods changed.</exception>
    public async Task<OperationResult> MergeAsync(
        LibraryInfo library, MergeRequest request, IProgress<MergeProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(request);
        var paths = new GamePaths(library.RootPath);
        var check = request.Check;
        progress?.Report(new MergeProgress(MergeStage.Checking, 0, check.Included.Count));

        var target = CheckTarget(paths, library, request);
        if (!check.CanMerge)
        {
            throw new OperationRefusedException(check.IsTooBig
                ? $"Together they're {check.TotalBytes / (1024 * 1024):N0} MB; a merged file can be at most {MergeLimits.MaxBytes / (1024 * 1024):N0} MB."
                : "A merge needs at least two packages that can go in.");
        }

        // The game and a pending batch are checked again by the journal; asked now so a refusal doesn't come after
        // minutes of zipping and leave a finished archive nobody uses.
        await journal.EnsureCanStartAsync(library, ct).ConfigureAwait(false);
        CheckSpace(journal.MergeRoot, check.TotalBytes * 2);

        // Hashed now, not trusted from the index: the zip check and the unmerge compare against exactly these bytes.
        var originals = new List<MergeFileRecord>();
        foreach (var file in check.Included)
        {
            var full = Path.Combine(paths.Mods, file.RelativePath);
            if (!File.Exists(full))
            {
                throw new OperationRefusedException($"\"{file.RelativePath}\" is missing (moved or deleted since the last scan?). Rescan and try again.");
            }

            originals.Add(new MergeFileRecord(GamePaths.RootRelative(file.RelativePath, disabled: false), await ContentHasher.HashFileAsync(full, ct).ConfigureAwait(false), new FileInfo(full).Length));
        }

        var key = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(journal.MergeRoot, key);
        Directory.CreateDirectory(folder);

        await ZipAsync(paths, originals, Path.Combine(folder, MergeManifest.ArchiveName), progress, ct).ConfigureAwait(false);

        var staged = Path.Combine(folder, StagedPackageName);
        var taken = await WritePackageAsync(paths, check, staged, progress, ct).ConfigureAwait(false);
        var mergedHash = await ContentHasher.HashFileAsync(staged, ct).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;

        var manifest = new MergeManifest(
            MergeManifest.CurrentVersion, key, now, target, mergedHash, check.Policy,
            [.. originals.Select((o, i) => new MergeManifestFile(o.RelativePath, o.ContentHash, o.SizeBytes, taken[check.Included[i].Id]))]);
        await File.WriteAllTextAsync(Path.Combine(folder, MergeManifest.FileName), JsonSerializer.Serialize(manifest, Json), ct).ConfigureAwait(false);

        // Recorded before the batch, so a crash mid-batch still knows where the archive is. It counts as live only once
        // its batch is done (MergeRepository.ListAsync finds the batch by its first step).
        var mergeId = await merges.AddAsync(library.Id, new MergeRecord(0, key, null, target, mergedHash, new FileInfo(staged).Length, now, originals), ct).ConfigureAwait(false);

        var name = Path.GetFileName(target);
        var plan = new OperationPlan(
            OperationKind.Merge,
            string.Create(CultureInfo.InvariantCulture, $"Merged {originals.Count:N0} packages into {name}"),
            [new PlannedStep(StepAction.Move, staged, target), .. originals.Select(o => new PlannedStep(StepAction.Trash, o.RelativePath))]);

        progress?.Report(new MergeProgress(MergeStage.MovingFiles, 0, plan.FileCount));
        OperationResult result;
        try
        {
            result = await journal.RunAsync(library, plan, new Progress<OperationProgress>(p => progress?.Report(new MergeProgress(MergeStage.MovingFiles, p.Done, p.Total))), ct).ConfigureAwait(false);
        }
        catch (OperationRefusedException)
        {
            await merges.RemoveAsync(mergeId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        await merges.SetOperationAsync(mergeId, result.OperationId, CancellationToken.None).ConfigureAwait(false);
        if (result.Status == OperationStatus.Done)
        {
            // The merged file is new to the index; a quick incremental scan adds it (and its resources).
            await indexer.IndexAsync(paths, ct: ct).ConfigureAwait(false);
            progress?.Report(new MergeProgress(MergeStage.Done, plan.FileCount, plan.FileCount));
        }

        return result;
    }

    /// <summary>The root-relative target, refused unless it's a .package name in Mods, deep enough to load, and new.</summary>
    private static string CheckTarget(GamePaths paths, LibraryInfo library, MergeRequest request)
    {
        var target = request.TargetPath.Trim();
        var name = Path.GetFileName(target);
        if (!GamePaths.TrySplitIndexed(target, out var inMods, out var disabled) || disabled
            || !name.EndsWith(".package", StringComparison.OrdinalIgnoreCase) || name.Length <= ".package".Length
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new OperationRefusedException("The merged file needs a name ending in .package, in a folder inside Mods.");
        }

        var depth = inMods.Count(c => c is '\\' or '/');
        var maxDepth = library.MaxPackageDepth >= 0 ? library.MaxPackageDepth : ResourceCfg.DefaultMaxPackageDepth;
        if (depth > maxDepth)
        {
            throw new OperationRefusedException($"That folder is deeper than Resource.cfg loads ({maxDepth} folders inside Mods).");
        }

        if (File.Exists(Path.Combine(paths.Root, target)) || Directory.Exists(Path.Combine(paths.Root, target)))
        {
            throw new OperationRefusedException($"\"{name}\" already exists there. Pick another name.");
        }

        if (Path.GetFullPath(Path.Combine(paths.Root, target)) is var full && !full.StartsWith(Path.GetFullPath(paths.Mods) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new OperationRefusedException("The merged file has to stay inside Mods.");
        }

        return target;
    }

    internal static void CheckSpace(string folder, long bytes)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder);
            if (drive.AvailableFreeSpace < bytes + Preflight.SpaceMargin)
            {
                throw new OperationRefusedException(
                    $"Not enough free space on {drive.Name}: {bytes / (1024 * 1024):N0} MB needed, {drive.AvailableFreeSpace / (1024 * 1024):N0} MB free.");
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // A drive DriveInfo can't read: writing the archive will report a full disk itself.
        }
    }

    /// <summary>Zips the originals (entry names are their root-relative paths), then reads every entry back against its hash.</summary>
    private static async Task ZipAsync(GamePaths paths, List<MergeFileRecord> originals, string zipPath, IProgress<MergeProgress>? progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            for (var i = 0; i < originals.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                // Packages are compressed inside already; "fastest" costs little space and a lot less time.
                archive.CreateEntryFromFile(Path.Combine(paths.Root, originals[i].RelativePath), EntryName(originals[i].RelativePath), CompressionLevel.Fastest);
                progress?.Report(new MergeProgress(MergeStage.ZippingOriginals, i + 1, originals.Count));
            }
        }, ct).ConfigureAwait(false);

        var problems = await VerifyArchiveAsync(zipPath, originals, ct).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            throw new OperationRefusedException(["The archive of the originals didn't check out, so nothing was merged.", .. problems]);
        }
    }

    /// <summary>Every original is in the zip, byte for byte. Empty when it is.</summary>
    internal static async Task<IReadOnlyList<string>> VerifyArchiveAsync(string zipPath, IReadOnlyList<MergeFileRecord> originals, CancellationToken ct)
    {
        var problems = new List<string>();
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var original in originals)
        {
            if (archive.GetEntry(EntryName(original.RelativePath)) is not { } entry)
            {
                problems.Add($"\"{original.RelativePath}\" is missing from the archive.");
                continue;
            }

            var stream = entry.Open();
            await using (stream.ConfigureAwait(false))
            {
                if (await ContentHasher.HashStreamAsync(stream, ct).ConfigureAwait(false) != original.ContentHash)
                {
                    problems.Add($"\"{original.RelativePath}\" in the archive isn't the same as the original.");
                }
            }
        }

        return problems;
    }

    internal static string EntryName(string rootRelative) => rootRelative.Replace('\\', '/');

    /// <summary>
    /// Copies each resource from the file it comes from, still compressed the way it was, into a new package.
    /// Returns how many resources each file gave (by file id).
    /// </summary>
    private static async Task<IReadOnlyDictionary<long, int>> WritePackageAsync(
        GamePaths paths, MergeCheck check, string outputPath, IProgress<MergeProgress>? progress, CancellationToken ct)
    {
        var winners = check.Collisions.ToDictionary(c => c.Key, c => c.Winner.Id);
        var taken = check.Included.ToDictionary(f => f.Id, _ => 0);
        var total = check.Included.Sum(f => check.Keys[f.Id].Count);
        var done = 0;

        var output = new DataBasePackedFile();
        await using (output.ConfigureAwait(false))
        {
            foreach (var file in check.Included)
            {
                var opened = await PackageFile.OpenReadAsync(Path.Combine(paths.Mods, file.RelativePath), ct).ConfigureAwait(false);
                await using (opened.ConfigureAwait(false))
                {
                    var source = opened.Package;
                    foreach (var key in await source.GetKeysAsync(cancellationToken: ct).ConfigureAwait(false))
                    {
                        var tgi = new Tgi((uint)key.Type, key.Group, key.FullInstance);
                        done++;
                        if (!MergeChecker.Counts(tgi) || (winners.TryGetValue(tgi, out var winner) && winner != file.Id))
                        {
                            continue;
                        }

                        await CopyAsync(source, output, key, ct).ConfigureAwait(false);
                        taken[file.Id]++;
                        if (done % 64 == 0)
                        {
                            progress?.Report(new MergeProgress(MergeStage.WritingPackage, done, total));
                        }
                    }
                }
            }

            progress?.Report(new MergeProgress(MergeStage.WritingPackage, total, total));
            await output.SaveAsAsync(outputPath, cancellationToken: ct).ConfigureAwait(false);
        }

        return taken;
    }

    /// <summary>The resource's stored bytes as they are (no decompress and recompress), with its compression kept.</summary>
    private static async Task CopyAsync(DataBasePackedFile source, DataBasePackedFile output, ResourceKey key, CancellationToken ct)
    {
        var mode = source.GetExplicitCompressionMode(key);
        var raw = await source.GetRawAsync(key, cancellationToken: ct).ConfigureAwait(false);
        var supplied = mode switch
        {
            CompressionMode.ForceZLib or CompressionMode.CallerSuppliedZLib => CompressionMode.CallerSuppliedZLib,
            CompressionMode.ForceInternal or CompressionMode.CallerSuppliedInternal => CompressionMode.CallerSuppliedInternal,
            CompressionMode.CallerSuppliedStreamable => CompressionMode.CallerSuppliedStreamable,
            _ => (CompressionMode?)null,
        };

        if (supplied is { } compressed)
        {
            var size = await source.GetSizeAsync(key, ct).ConfigureAwait(false);
            await output.SetRawAsync(key, raw, compressed, size, ct).ConfigureAwait(false);
        }
        else
        {
            await output.SetAsync(key, raw, CompressionMode.ForceOff, ct).ConfigureAwait(false);
        }
    }
}
