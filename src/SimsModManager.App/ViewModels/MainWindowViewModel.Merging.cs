using System.Globalization;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Merging;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Merge and unmerge in the shell: the Merge dialog over the library, the Merged page, and running both through
/// the journal (Core's <see cref="Merger"/> and <see cref="Unmerger"/> build the batches).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void SubscribeMerging()
    {
        Library.MergeRequested += (_, items) => LastOperation = OpenMergeAsync(items);
        Merged.UnmergeRequested += (_, merge) => RequestUnmerge(merge);
        Merged.UndoRequested += (_, record) => RequestHistoryAction(new HistoryRequest(HistoryAction.Undo, record));
    }

    /// <summary>The merges whose file is in the library, and what each was made from.</summary>
    private async Task<IReadOnlyList<ActiveMerge>> FindMergesAsync(LibraryInfo library, IReadOnlyList<IndexedFile> listed) =>
        ActiveMerge.Find(await mergeRepository.ListAsync(library.Id, _lifetime.Token), listed);

    /// <summary>The originals' creators, by their root-relative path: detected from their names (they left the index when merged).</summary>
    private static Dictionary<string, string?> OriginalCreators(IReadOnlyList<ActiveMerge> merges, CreatorRuleSet rules)
    {
        var paths = merges.SelectMany(m => m.Record.Files).Select(f => f.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var inputs = paths.Select(p => new CreatorInput(GamePaths.TrySplitIndexed(p, out var inMods, out _) ? inMods : p)).ToList();
        var detected = CreatorDetector.Detect(inputs, rules);
        return paths.Select((p, i) => (p, detected[i] is { IsConfident: true } c ? c.Name : null))
            .ToDictionary(x => x.p, x => x.Item2, StringComparer.OrdinalIgnoreCase);
    }

    private async Task OpenMergeAsync(IReadOnlyList<LibraryItem> items)
    {
        if (CurrentLibrary is not { } library || Overlay is not null || IsWorking || items.Count < 2)
        {
            return;
        }

        var paths = new GamePaths(library.RootPath);
        var files = items.Select(i => i.File).ToList();
        var dialog = new MergeDialogViewModel(
            items,
            (policy, ct) => Task.Run(() => MergeChecker.CheckAsync(paths, files, policy, ct), ct),
            (request, progress) => RunMergeAsync(library, request, progress),
            FreeSpaceText(journal.MergeRoot));
        dialog.Closed += (_, _) =>
        {
            if (Overlay == dialog)
            {
                Overlay = null;
            }

            dialog.Dispose();
        };
        Overlay = dialog;
        await dialog.LoadAsync();
    }

    private async Task RunMergeAsync(LibraryInfo library, MergeRequest request, IProgress<MergeProgress> progress)
    {
        // A merged package keeps the category the user chose only if every original had that same one. From the database,
        // not the library's items, which a reload still running may not have caught up with.
        var assignments = await categoryRepository.AssignmentsAsync(library.Id, _lifetime.Token);
        var chosen = request.Check.Included.Select(f => assignments.TryGetValue(f.Id, out var key) ? key : (CategoryKey?)null).Distinct().ToList();
        var shared = chosen.Count == 1 ? chosen[0] : null;

        var merged = false;
        await RunAsync(library, "Merging…", touchesMods: true, async (_, ct) =>
        {
            var result = await merger.MergeAsync(library, request, progress, ct);
            merged = result.Succeeded;
            return result;
        });

        var target = request.TargetPath.Trim().Replace('/', '\\');
        if (merged && shared is { } key
            && _items.FirstOrDefault(i => string.Equals(i.RootRelativePath, target, StringComparison.OrdinalIgnoreCase)) is { } made)
        {
            await AssignCategoryAsync(new CategoryAssignRequest([made.Id], key), offerUndo: false);
        }

        // The reload closed the dialog; show what was made (or the banner says why not).
        Overlay = null;
        if (merged)
        {
            Sidebar.Open(LibraryScope.Merged);
        }
    }

    internal void RequestUnmerge(ActiveMerge merge)
    {
        if (LibraryForBatch() is not { } library)
        {
            return;
        }

        LastOperation = UnmergeAsync(library, merge);
    }

    private async Task UnmergeAsync(LibraryInfo library, ActiveMerge merge)
    {
        long? done = null;
        await RunAsync(library, "Unmerging…", touchesMods: true, async (_, ct) =>
        {
            var result = await unmerger.UnmergeAsync(library, merge, progress: null, ct);
            done = result.Succeeded ? result.OperationId : null;
            return result;
        });

        if (done is { } id && LastUndoable?.Id == id)
        {
            Merged.Notice = LastUndoable;
        }
    }

    /// <summary>"C: has 180 GB free" for the merge dialog's archive line; empty when the drive can't be read.</summary>
    private static string FreeSpaceText(string folder)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder);
            return $"{drive.Name.TrimEnd('\\')} has {Formatting.FileSize(drive.AvailableFreeSpace, CultureInfo.CurrentCulture)} free";
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
