using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Data;
using SimsModManager.Core.Duplicates;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The shell's file operations: the panes ask (disable, enable, delete, undo, resume…), the shell plans the batch,
/// runs it through the <see cref="OperationJournal"/>, reports refusals and failures, and reloads the library.
/// One batch at a time; the journal checks that the game is closed right before it starts.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>A batch is running: other file actions and the rescan wait.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RescanCommand), nameof(OrganizeCommand), nameof(UndoLastCommand), nameof(ClearThumbnailCacheCommand))]
    public partial bool IsWorking { get; private set; }

    /// <summary>"Moving to the trash · 37 of 120" in the status bar's activity pill while a batch runs.</summary>
    [ObservableProperty]
    public partial string WorkingText { get; private set; } = "";

    /// <summary>How far the running batch is, 0–1, once its size is known (<see cref="IsWorkingProgressKnown"/>).</summary>
    [ObservableProperty]
    public partial double WorkingFraction { get; private set; }

    /// <summary>False until the batch reports its size: the progress line then moves without a percentage.</summary>
    [ObservableProperty]
    public partial bool IsWorkingProgressKnown { get; private set; }

    /// <summary>The newest batch, when it can still be undone: the status bar's "Undo available" link.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUndo), nameof(UndoText))]
    [NotifyCanExecuteChangedFor(nameof(UndoLastCommand))]
    public partial OperationRecord? LastUndoable { get; private set; }

    public bool HasUndo => LastUndoable is not null;
    public string UndoText => LastUndoable is { } last ? $"Undo available: “{last.Description}”" : "";

    /// <summary>A batch that was interrupted, failed, or didn't finish rolling back: the recovery banner.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttention), nameof(AttentionText), nameof(AttentionCanResume),
        nameof(AttentionResumeText), nameof(AttentionRollBackText), nameof(AttentionCanAbandon))]
    public partial OperationRecord? Attention { get; private set; }

    public bool HasAttention => Attention is not null;

    public string AttentionText => Attention switch
    {
        { Status: OperationStatus.Running } a => $"“{a.Description}” was interrupted: CC Organizer closed before it finished. Some files may already have moved.",
        { Status: OperationStatus.RollingBack } a => $"Rolling back “{a.Description}” didn't finish. Some files are still where the batch put them.",
        { } a => $"“{a.Description}” stopped part-way. Some files moved, the rest didn't.",
        _ => "",
    };

    public bool AttentionCanResume => Attention?.Status is OperationStatus.Running or OperationStatus.Failed;
    public bool AttentionCanAbandon => Attention?.CanAbandon == true;
    public string AttentionResumeText => Attention?.Status == OperationStatus.Failed ? "Retry" : "Resume";
    public string AttentionRollBackText => Attention?.Status == OperationStatus.RollingBack ? "Continue roll back" : "Roll back";

    /// <summary>After mods changed: offer to clear the game's thumbnail cache, which would otherwise show stale pictures.</summary>
    [ObservableProperty]
    public partial bool OfferThumbnailCacheClear { get; private set; }

    /// <summary>What fills the middle: the library grid, or a page a sidebar row opened (History, Duplicates).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLibrary), nameof(ShowHistory), nameof(ShowDuplicates), nameof(ShowProblems), nameof(ShowMerged), nameof(ShowDetails), nameof(MainColumnSpan))]
    public partial ShellPage Page { get; private set; }

    partial void OnPageChanged(ShellPage value) => Duplicates.IsShown = value == ShellPage.Duplicates;

    public bool ShowLibrary => Page == ShellPage.Library;
    public bool ShowHistory => Page == ShellPage.History;
    public bool ShowDuplicates => Page == ShellPage.Duplicates;
    public bool ShowProblems => Page == ShellPage.Problems;
    public bool ShowMerged => Page == ShellPage.Merged;

    /// <summary>The Duplicates, Problems and Merged pages have no use for the details pane and takes its room (design/phase8.html).</summary>
    public bool ShowDetails => Page is ShellPage.Library or ShellPage.History;

    public int MainColumnSpan => ShowDetails ? 1 : 2;

    /// <summary>For tests: the last batch started from the UI.</summary>
    internal Task LastOperation { get; private set; } = Task.CompletedTask;

    internal void RequestFileAction(FileActionRequest request)
    {
        if (CurrentLibrary is not { } library || Overlay is not null || request.Items.Count == 0)
        {
            return; // nothing to act on, or a scan is running (its results would race the batch's index updates)
        }

        if (IsWorking)
        {
            Problem = "Another change is still running. Wait for it to finish.";
            return;
        }

        var files = request.Items.Select(i => i.File).ToList();
        var (verb, plan) = request.Action switch
        {
            FileAction.Disable => ("Disabling", (Func<OperationPlan>)(() => OperationPlanner.Disable(new GamePaths(library.RootPath), files))),
            FileAction.Enable => ("Enabling", () => OperationPlanner.Enable(new GamePaths(library.RootPath), files)),
            _ => ("Moving to the trash", () => OperationPlanner.Trash(files)),
        };

        LastOperation = RunAsync(library, $"{verb}…", touchesMods: true, async (progress, ct) =>
        {
            // Planning checks names on disk: off the UI thread, like all file IO.
            var built = await Task.Run(plan, ct);
            return built.FileCount == 0 ? null : await journal.RunAsync(library, built, progress, ct);
        }, [.. files.Select(f => f.Id)]);
    }

    internal void RequestDuplicateTrash(IReadOnlyList<DuplicateChoice> choices)
    {
        if (CurrentLibrary is not { } library || Overlay is not null || choices.Count == 0)
        {
            return;
        }

        if (IsWorking)
        {
            Problem = "Another change is still running. Wait for it to finish.";
            return;
        }

        LastOperation = TrashDuplicatesAsync(library, choices);
    }

    private async Task TrashDuplicatesAsync(LibraryInfo library, IReadOnlyList<DuplicateChoice> choices)
    {
        long? done = null;
        await RunAsync(library, "Moving extra copies to the trash…", touchesMods: true, async (progress, ct) =>
        {
            var result = await journal.RunAsync(library, DuplicatePlanner.Trash(choices), progress, ct);
            done = result.Succeeded ? result.OperationId : null;
            return result;
        });

        // The page says what happened, with Undo, as long as it's the newest change.
        if (done is { } id && LastUndoable?.Id == id)
        {
            Duplicates.Notice = LastUndoable;
        }
    }

    internal void RequestHistoryAction(HistoryRequest request)
    {
        if (CurrentLibrary is not { } library || IsWorking || Overlay is not null)
        {
            return;
        }

        var operation = request.Operation;
        if (request.Action == HistoryAction.Abandon)
        {
            LastOperation = RunAsync(library, "Saving…", touchesMods: false, async (_, ct) =>
            {
                await journal.AbandonAsync(operation.Id, ct);
                return null;
            });
            return;
        }

        var touchesMods = operation.Kind != OperationKind.ClearThumbnailCache;
        LastOperation = request.Action switch
        {
            HistoryAction.Undo => RunAsync(library, "Undoing…", touchesMods, (p, ct) => Nullable(journal.UndoAsync(library, operation.Id, p, ct))),
            HistoryAction.Resume => RunAsync(library, "Resuming…", touchesMods, (p, ct) => Nullable(journal.ResumeAsync(library, operation.Id, p, ct))),
            _ => RunAsync(library, "Rolling back…", touchesMods, (p, ct) => Nullable(journal.RollBackAsync(library, operation.Id, p, ct))),
        };
    }

    [RelayCommand(CanExecute = nameof(CanUndoLast))]
    private void UndoLast()
    {
        if (LastUndoable is { } last)
        {
            RequestHistoryAction(new HistoryRequest(HistoryAction.Undo, last));
        }
    }

    private bool CanUndoLast() => LastUndoable is not null && !IsWorking;

    [RelayCommand]
    private void ResumeAttention() => AttentionAction(HistoryAction.Resume);

    [RelayCommand]
    private void RollBackAttention() => AttentionAction(HistoryAction.RollBack);

    [RelayCommand]
    private void AbandonAttention() => AttentionAction(HistoryAction.Abandon);

    private void AttentionAction(HistoryAction action)
    {
        if (Attention is { } attention)
        {
            RequestHistoryAction(new HistoryRequest(action, attention));
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearThumbnailCache))]
    private void ClearThumbnailCache()
    {
        OfferThumbnailCacheClear = false;
        if (CurrentLibrary is not { } library)
        {
            return;
        }

        LastOperation = RunAsync(library, "Clearing the thumbnail cache…", touchesMods: false, async (progress, ct) =>
        {
            var plan = await Task.Run(() => OperationPlanner.ClearThumbnailCache(new GamePaths(library.RootPath)), ct);
            return plan is null ? null : await journal.RunAsync(library, plan, progress, ct);
        });
    }

    private bool CanClearThumbnailCache() => !IsWorking;

    [RelayCommand]
    private void DismissThumbnailCacheOffer() => OfferThumbnailCacheClear = false;

    /// <summary>
    /// Runs one journal call with the busy state, progress and error reporting around it, then reloads the library
    /// and the journal state. <paramref name="run"/> returns null when there was nothing to run.
    /// </summary>
    private async Task RunAsync(
        LibraryInfo library, string workingText, bool touchesMods,
        Func<IProgress<OperationProgress>, CancellationToken, Task<OperationResult?>> run,
        IReadOnlyCollection<long>? changing = null)
    {
        Problem = null;
        IsWorking = true;
        WorkingText = workingText;
        WorkingFraction = 0;
        IsWorkingProgressKnown = false;

        // The cards being changed dim, and the details pane's actions wait and say why (design/busy-feedback.html).
        var verb = workingText.TrimEnd('…');
        Library.SetChanging(changing);
        Details.WaitingFor = $"Waiting for “{verb}” to finish";
        var progress = new Progress<OperationProgress>(p =>
        {
            if (!IsWorking)
            {
                return; // a report queued before the batch ended must not bring back a finished pill
            }

            // The journal counts steps (made folders as well as moved files), so a share reads truer than "2 of 4" for two files.
            WorkingText = p.Total > 0 ? $"{verb} · {100 * p.Done / p.Total}%" : $"{verb}…";
            IsWorkingProgressKnown = p.Total > 0;
            WorkingFraction = p.Total > 0 ? (double)p.Done / p.Total : 0;
        });

        try
        {
            var result = await run(progress, _lifetime.Token);
            if (result is { Status: OperationStatus.Failed or OperationStatus.RollingBack } failed)
            {
                Problem = $"Stopped: {failed.Error} Nothing else was changed; choose what to do in the banner above.";
            }
            else if (result is { Succeeded: true } && touchesMods)
            {
                OfferThumbnailCacheClear = await Task.Run(() => OperationPlanner.ClearThumbnailCache(new GamePaths(library.RootPath)) is not null);
            }
        }
        catch (OperationRefusedException e)
        {
            Problem = e.Reasons.Count == 1 ? e.Message : string.Join(" ", e.Reasons.Take(3)) + (e.Reasons.Count > 3 ? $" (and {e.Reasons.Count - 3} more)" : "");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return; // closing: the journal left the batch ready to resume next time
        }
        catch (Exception e)
        {
            LogOperationFailed(logger, e);
            Problem = $"Something went wrong: {e.Message}";
        }
        finally
        {
            IsWorking = false;
            WorkingText = "";
            Library.SetChanging(null);
            Details.WaitingFor = null;
        }

        try
        {
            await ShowLibraryAsync(library);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogOperationFailed(logger, e);
            Problem ??= $"The library couldn't be reloaded: {e.Message}";
        }
    }

    /// <summary>Undo link, recovery banner and History list, from the journal.</summary>
    private async Task RefreshJournalAsync(LibraryInfo library)
    {
        var all = await operations.ListAsync(library.Id, ct: _lifetime.Token);
        History.Load(all);
        LastUndoable = all.Count > 0 && all[0].CanUndo ? all[0] : null;
        if (Duplicates.Notice is { } notice && LastUndoable?.Id != notice.Id)
        {
            Duplicates.Notice = null; // undone, or no longer the newest: its Undo would mean something else now
        }

        if (Merged.Notice is { } unmerged && LastUndoable?.Id != unmerged.Id)
        {
            Merged.Notice = null;
        }

        if (Problems.Notice is { Operation: { } fixedBy } && LastUndoable?.Id != fixedBy.Id)
        {
            Problems.Notice = null;
        }

        // Its own query: History shows only the newest batches, but a stopped one must never drop out of reach.
        Attention = await operations.ListNeedingAttentionAsync(library.Id, _lifetime.Token) is [var oldest, ..] ? oldest : null;
    }

    private static async Task<OperationResult?> Nullable(Task<OperationResult> task) => await task;

    [LoggerMessage(Level = LogLevel.Error, Message = "A file operation failed unexpectedly")]
    private static partial void LogOperationFailed(ILogger logger, Exception exception);
}
