using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Problems;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Problems page's side of the shell: gathering what it shows after each load, and running what it asks for.
/// Fixes go through the journal like every other batch; "Not a problem" is remembered in the index.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Builds the page's snapshot. The fix plans read the disk for free names, so they're made off the UI thread.</summary>
    private async Task<ProblemsSnapshot> GatherProblemsAsync(
        LibraryInfo library, IReadOnlyList<IndexedFile> listed, IReadOnlyList<LibraryItem> items, IReadOnlyList<Core.Duplicates.DuplicateSet> duplicates)
    {
        var conflicts = await files.GetConflictsAsync(library.Id, _lifetime.Token);
        var dismissed = await problemRepository.GetDismissedConflictsAsync(library.Id, _lifetime.Token);
        var paths = new GamePaths(library.RootPath);
        var depth = library.MaxPackageDepth >= 0 ? library.MaxPackageDepth : ResourceCfg.DefaultMaxPackageDepth;

        return await Task.Run(() => new ProblemsSnapshot(
            items,
            ProblemFixer.ScriptsUp(paths, listed, depth),
            ProblemFixer.PackagesUp(paths, listed, depth),
            ProblemFixer.TrayFiles(paths, listed, depth),
            ProblemFixer.Damaged(listed),
            [.. ConflictGroup.FromConflicts(conflicts).Where(g => !dismissed.Contains(g.NamesKey))],
            duplicates.Count,
            duplicates.Sum(d => d.Files.Count),
            duplicates.Sum(d => d.ReclaimableBytes),
            depth,
            library.LastScanUtc), _lifetime.Token);
    }

    /// <summary>The sidebar's Problems count: files with a problem, plus the files of conflicts not marked "Not a problem".</summary>
    private static int CountProblemFiles(ProblemsSnapshot snapshot) =>
        snapshot.Items.Where(i => i.HasProblem).Select(i => i.Id)
            .Union(snapshot.Conflicts.SelectMany(c => c.Files).Select(f => f.Id))
            .Count();

    private void SubscribeProblems()
    {
        Problems.FixConfirmed += (_, plan) => RequestProblemFix(plan);
        Problems.TrashDamagedRequested += (_, damaged) => RequestProblemTrash(damaged);
        Problems.DisableRequested += (_, file) => RequestConflictDisable(file);
        Problems.DismissConflictRequested += (_, group) => LastOperation = DismissConflictAsync(group);
        Problems.RescanRequested += (_, _) => RescanCommand.Execute(null);
        Problems.OpenDuplicatesRequested += (_, _) => Sidebar.Open(LibraryScope.Duplicates);
        Problems.UndoRequested += (_, notice) => UndoProblemNotice(notice);
    }

    /// <summary>The library to run a batch on, or null when one can't start now (a scan or another batch is running).</summary>
    private LibraryInfo? LibraryForBatch()
    {
        if (CurrentLibrary is not { } library || Overlay is not null)
        {
            return null;
        }

        if (IsWorking)
        {
            Problem = "Another change is still running. Wait for it to finish.";
            return null;
        }

        return library;
    }

    internal void RequestProblemFix(FixPlan plan)
    {
        // Checked again here: the page only offers an executable plan, but a plan that breaks an Organize rule must
        // never reach the journal, whoever asks.
        if (!plan.IsExecutable || LibraryForBatch() is not { } library)
        {
            return;
        }

        LastOperation = RunProblemBatchAsync(library, "Moving files…", (progress, ct) => journal.RunAsync(library, plan.Operation, progress, ct));
    }

    internal void RequestProblemTrash(IReadOnlyList<IndexedFile> damaged)
    {
        if (damaged.Count == 0 || LibraryForBatch() is not { } library)
        {
            return;
        }

        LastOperation = RunProblemBatchAsync(library, "Moving to the trash…",
            (progress, ct) => journal.RunAsync(library, ProblemFixer.TrashDamaged(damaged), progress, ct));
    }

    private void RequestConflictDisable(IndexedFile file)
    {
        if (Problems.Items.FirstOrDefault(i => i.Id == file.Id) is { } item)
        {
            RequestFileAction(new FileActionRequest(FileAction.Disable, [item]));
        }
    }

    private async Task RunProblemBatchAsync(
        LibraryInfo library, string workingText, Func<IProgress<Core.Operations.OperationProgress>, CancellationToken, Task<Core.Operations.OperationResult>> run)
    {
        long? done = null;
        await RunAsync(library, workingText, touchesMods: true, async (progress, ct) =>
        {
            var result = await run(progress, ct);
            done = result.Succeeded ? result.OperationId : null;
            return result;
        });

        // The page says what happened, with Undo, as long as it's the newest change.
        if (done is { } id && LastUndoable is { } last && last.Id == id)
        {
            Problems.Notice = new ProblemNotice($"{last.Description} · Undo puts them back", Operation: last);
        }
    }

    private async Task DismissConflictAsync(ConflictGroup group)
    {
        if (CurrentLibrary is not { } library)
        {
            return;
        }

        await problemRepository.DismissConflictAsync(library.Id, group.NamesKey, time.GetUtcNow().UtcDateTime, _lifetime.Token);
        await ShowLibraryAsync(library);
        var names = string.Join(" ↔ ", group.Files.Select(f => Path.GetFileNameWithoutExtension(f.RelativePath)));
        Problems.Notice = new ProblemNotice($"“{names}” marked as not a problem", DismissedConflict: group.NamesKey);
    }

    private void UndoProblemNotice(ProblemNotice notice)
    {
        if (notice.Operation is { } operation)
        {
            RequestHistoryAction(new HistoryRequest(HistoryAction.Undo, operation));
        }
        else if (notice.DismissedConflict is { } key && CurrentLibrary is { } library)
        {
            LastOperation = RestoreConflictAsync(library, key);
        }
    }

    private async Task RestoreConflictAsync(LibraryInfo library, string namesKey)
    {
        await problemRepository.RestoreConflictAsync(library.Id, namesKey, _lifetime.Token);
        await ShowLibraryAsync(library);
    }
}
