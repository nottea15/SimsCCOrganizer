using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scripts;

namespace SimsModManager.Core.Scanning;

/// <summary>
/// Scans a Mods folder (and Mods_Disabled, if there is one): enumerate → inspect in parallel → classify → find
/// duplicates and conflicts. Read-only: never modifies a file. One bad file never aborts the scan (CLAUDE.md rule 5).
/// </summary>
/// <remarks>
/// Pipeline: a producer task walks the folder tree and writes FileInfos into a bounded <see cref="Channel{T}"/>;
/// <see cref="Parallel.ForEachAsync{TSource}(IAsyncEnumerable{TSource}, ParallelOptions, Func{TSource, CancellationToken, ValueTask})"/>
/// drains it with N concurrent inspectors. The bound applies back-pressure: if disks/CPU are slower than
/// enumeration, the producer waits instead of filling memory with 100k pending items.
/// </remarks>
public static class ModScanner
{
    private static readonly bool[] EnabledThenDisabled = [false, true];

    public static async Task<ScanResult> ScanAsync(
        GamePaths paths,
        ScanOptions? options = null,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new ScanOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxDegreeOfParallelism, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ProgressInterval, 1, nameof(options));
        if (!Directory.Exists(paths.Mods))
        {
            throw new DirectoryNotFoundException($"Mods folder not found: {paths.Mods}");
        }

        var stopwatch = Stopwatch.StartNew();
        var maxPackageDepth = await ResourceCfg.ReadMaxPackageDepthAsync(paths, ct).ConfigureAwait(false);

        var channel = Channel.CreateBounded<(FileInfo File, bool Disabled)>(new BoundedChannelOptions(512)
        {
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        var found = 0;
        var inspected = 0;
        var enumerationDone = false;

        // The producer gets its own token: if the consumers fail for any reason (not only cancellation), we
        // cancel it, otherwise it would wait forever on a full channel and leak a task + directory handle.
        using var producerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var producerToken = producerCts.Token;

        var producer = Task.Run(async () =>
        {
            try
            {
                var enumeration = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.System,
                };

                foreach (var disabled in EnabledThenDisabled)
                {
                    var folder = new DirectoryInfo(paths.FolderFor(disabled));
                    if (disabled && !folder.Exists)
                    {
                        continue; // nothing has been disabled yet
                    }

                    foreach (var file in folder.EnumerateFiles("*", enumeration))
                    {
                        Interlocked.Increment(ref found);
                        await channel.Writer.WriteAsync((file, disabled), producerToken).ConfigureAwait(false);
                    }
                }

                Volatile.Write(ref enumerationDone, true);
                channel.Writer.Complete();
            }
            catch (Exception ex)
            {
                channel.Writer.Complete(ex);
                throw;
            }
        }, producerToken);

        var results = new ConcurrentBag<ModFile>();
        var skipped = new ConcurrentBag<ModPath>();
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = options.MaxDegreeOfParallelism, CancellationToken = ct };

        try
        {
            await Parallel.ForEachAsync(channel.Reader.ReadAllAsync(ct), parallel, async (entry, token) =>
            {
                var (file, disabled) = entry;
                var root = paths.FolderFor(disabled);
                if (options.ShouldInspect is { } shouldInspect
                    && new ModPath(Path.GetRelativePath(root, file.FullName), disabled) is var where
                    && !shouldInspect(file, where))
                {
                    skipped.Add(where);
                }
                else
                {
                    results.Add(await InspectFileAsync(file, root, disabled, maxPackageDepth, options.ComputeHashes, token).ConfigureAwait(false));
                }

                var done = Interlocked.Increment(ref inspected);
                if (done % options.ProgressInterval == 0)
                {
                    progress?.Report(new ScanProgress(Volatile.Read(ref found), done, file.FullName, Volatile.Read(ref enumerationDone)));
                }
            }).ConfigureAwait(false);
        }
        catch
        {
            await producerCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await producer.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected: we just cancelled it. The consumer's exception below is the one that matters.
            }

            throw;
        }

        await producer.ConfigureAwait(false);

        var files = results.OrderBy(f => f.Disabled).ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        progress?.Report(new ScanProgress(found, inspected, null, true));

        return new ScanResult(paths, maxPackageDepth, files, FindDuplicates(files), FindConflicts(files), stopwatch.Elapsed, [.. skipped]);
    }

    /// <summary>
    /// Inspects one file. Never throws except for cancellation: failures become a Corrupt result.
    /// <paramref name="folder"/> is Mods, or Mods_Disabled for a <paramref name="disabled"/> file.
    /// </summary>
    internal static async Task<ModFile> InspectFileAsync(
        FileInfo file, string folder, bool disabled, int maxPackageDepth, bool computeHash, CancellationToken ct)
    {
        var relative = Path.GetRelativePath(folder, file.FullName);
        var depth = relative.Count(c => c == Path.DirectorySeparatorChar);
        var kind = FileKinds.FromPath(file.Name);

        PackageSummary? package = null;
        ScriptSummary? script = null;
        string? hash = null;
        string? error = null;
        var problems = FileProblems.None;

        try
        {
            if (file.Length == 0)
            {
                problems |= FileProblems.EmptyFile;
            }
            else
            {
                if (computeHash)
                {
                    hash = await ContentHasher.HashFileAsync(file.FullName, ct).ConfigureAwait(false);
                }

                if (kind == FileKind.Package)
                {
                    package = await PackageInspector.InspectAsync(file.FullName, ct).ConfigureAwait(false);
                }
                else if (kind == FileKind.Script)
                {
                    script = ScriptInspector.Inspect(file.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Truncated downloads, non-DBPF files renamed to .package, broken zips, locked files...
            // Libraries often wrap the real cause; the innermost exception is the useful message.
            var root = ex;
            while (root.InnerException is not null)
            {
                root = root.InnerException;
            }

            error = $"{root.GetType().Name}: {root.Message}";

            // A locked file (antivirus, OneDrive, Sims 4 Studio has it open) is not a broken file. Keeping the two
            // apart matters: a later "clean up corrupt files" action must never offer healthy CC.
            // EndOfStreamException is an IOException too, but it means the file really is truncated.
            problems |= IsAccessProblem(ex) || IsAccessProblem(root) ? FileProblems.Unreadable : FileProblems.Corrupt;
        }

        var inspectable = kind is FileKind.Package or FileKind.Script;
        FileClassification classification;
        if (inspectable && problems.HasFlag(FileProblems.Unreadable))
        {
            classification = FileClassification.Unknown; // we couldn't look inside; don't guess
        }
        else if (inspectable && (problems & (FileProblems.Corrupt | FileProblems.EmptyFile)) != 0)
        {
            classification = FileClassification.Corrupt;
        }
        else
        {
            classification = Classifier.Classify(kind, package);
        }

        problems |= PlacementProblems(kind, depth, maxPackageDepth, disabled);

        // Read separately from the content: a missing or odd stream says nothing about the file itself.
        var zone = ZoneIdentifierReader.TryRead(file.FullName);

        return new ModFile(file.FullName, relative, file.Length, file.LastWriteTimeUtc, kind, depth,
            hash, classification, problems, package, script, error, disabled, zone);
    }

    /// <summary>The problems that depend only on where a file is, not on its content.</summary>
    internal const FileProblems Placement =
        FileProblems.ScriptTooDeep | FileProblems.PackageTooDeep | FileProblems.TrayFileInMods | FileProblems.UnextractedArchive;

    /// <summary>
    /// The <see cref="Placement"/> problems of a file of <paramref name="kind"/> at <paramref name="depth"/>.
    /// Placement is about what the game loads, and it doesn't load disabled files: flagging those would fill the
    /// Problems list with files the user deliberately switched off. Also used when a file is moved, so its flags
    /// follow it without a re-inspection.
    /// </summary>
    internal static FileProblems PlacementProblems(FileKind kind, int depth, int maxPackageDepth, bool disabled) =>
        disabled ? FileProblems.None : kind switch
        {
            FileKind.Script when depth > ResourceCfg.MaxScriptDepth => FileProblems.ScriptTooDeep,
            FileKind.Package when depth > maxPackageDepth => FileProblems.PackageTooDeep,
            FileKind.TrayItem => FileProblems.TrayFileInMods,
            FileKind.Archive => FileProblems.UnextractedArchive,
            _ => FileProblems.None,
        };

    private static bool IsAccessProblem(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && ex is not EndOfStreamException);

    internal static List<DuplicateGroup> FindDuplicates(IEnumerable<ModFile> files) =>
        files
            .Where(f => f.ContentHash is not null && f.SizeBytes > 0)
            .GroupBy(f => (Hash: f.ContentHash ?? "", f.SizeBytes)) // `?? ""` is unreachable after the filter; it avoids a `!`
            .Where(g => g.Count() > 1)
            .Select(g => new DuplicateGroup(g.Key.Hash, g.Key.SizeBytes, [.. g]))
            .OrderByDescending(g => g.SizeBytes * (g.Files.Count - 1)) // most wasted space first
            .ToList();

    /// <summary>
    /// Same TGI in packages with different content. Exact duplicates are excluded (they're reported as
    /// duplicates), and so are <see cref="ResourceTypes.IgnoredForConflicts"/> (string tables, tool metadata). Packages the game
    /// doesn't load (too deep, or disabled) can't conflict, so they're skipped. Without hashes, every shared TGI counts.
    /// </summary>
    internal static List<TgiConflict> FindConflicts(IEnumerable<ModFile> files)
    {
        var byKey = new Dictionary<Tgi, List<ModFile>>();
        foreach (var file in files)
        {
            if (file.Package is null || file.Disabled || file.Problems.HasFlag(FileProblems.PackageTooDeep))
            {
                continue;
            }

            foreach (var key in file.Package.Keys)
            {
                if (ResourceTypes.IsIgnoredForConflicts(key.Type))
                {
                    continue;
                }

                if (!byKey.TryGetValue(key, out var list))
                {
                    byKey[key] = list = [];
                }

                list.Add(file);
            }
        }

        return byKey
            .Where(kv => kv.Value.Count > 1 && !AllIdentical(kv.Value))
            .Select(kv => new TgiConflict(kv.Key, kv.Value))
            .OrderByDescending(c => c.Files.Count)
            .ToList();
    }

    /// <summary>True only when every file has the same known hash; an unknown hash proves nothing.</summary>
    private static bool AllIdentical(List<ModFile> files) =>
        files.All(f => f.ContentHash is not null) && files.Select(f => f.ContentHash).Distinct().Count() == 1;
}
