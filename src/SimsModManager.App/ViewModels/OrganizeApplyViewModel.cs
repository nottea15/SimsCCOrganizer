using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Organize wizard's Apply step: checks that the game is closed, makes the backup zip if asked (cancellable),
/// then runs the plan as one journal batch. The journal does its own game check and pre-flight right before it
/// starts; the early check here only saves waiting for a long backup that would then be refused.
/// </summary>
public sealed partial class OrganizeApplyViewModel(
    OperationJournal journal,
    GameProcessWatcher game,
    LibraryInfo library,
    GamePaths paths,
    BackupOptions backups,
    TimeProvider time,
    ILogger logger,
    CancellationToken lifetime) : ViewModelBase
{
    private CancellationTokenSource? _backupCancel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsFinished), nameof(CanGoBack), nameof(IsDone), nameof(IsBackingUp))]
    [NotifyCanExecuteChangedFor(nameof(CancelBackupCommand))]
    public partial ApplyPhase Phase { get; private set; }

    public bool IsRunning => Phase is ApplyPhase.Starting or ApplyPhase.BackingUp or ApplyPhase.Moving;
    public bool IsBackingUp => Phase == ApplyPhase.BackingUp;
    public bool IsDone => Phase == ApplyPhase.Done;

    /// <summary>The batch ran (fully or part-way): the shell must reload the library and the journal.</summary>
    public bool Applied => Phase is ApplyPhase.Done or ApplyPhase.Stopped;

    /// <summary>Nothing changed, so the user can go back to the preview and try again.</summary>
    public bool CanGoBack => Phase == ApplyPhase.NotStarted;

    /// <summary>Over, one way or the other: the wizard can only be closed.</summary>
    public bool IsFinished => Phase is ApplyPhase.Done or ApplyPhase.Stopped;

    [ObservableProperty]
    public partial string Heading { get; private set; } = "";

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    /// <summary>0–1 for the bar.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = "";

    /// <summary>The backup zip made this time, for the summary.</summary>
    [ObservableProperty]
    public partial string? BackupPath { get; private set; }

    public string Subtitle => Phase switch
    {
        ApplyPhase.Done => "Done · one Undo puts everything back",
        ApplyPhase.Stopped => "Stopped part-way",
        _ => "Keep the game closed until this finishes",
    };

    partial void OnPhaseChanged(ApplyPhase value) => OnPropertyChanged(nameof(Subtitle));

    /// <summary>Runs <paramref name="plan"/>, backing up first if asked. Never throws: the outcome is the phase and message.</summary>
    public async Task RunAsync(OrganizePlan plan, bool backupFirst)
    {
        ArgumentNullException.ThrowIfNull(plan);
        BackupPath = null;
        Progress = 0;
        ProgressText = "";
        if (!plan.IsExecutable)
        {
            // The preview never offers Apply for such a plan; this keeps one from ever reaching the journal.
            NotStarted("Organizing couldn't start", "The plan breaks a folder rule the game needs. Nothing was changed.");
            return;
        }

        // Running from here on, before the first await: the wizard must not close while this goes on.
        Phase = ApplyPhase.Starting;
        Heading = "Starting…";
        Message = "Checking that The Sims 4 is closed.";

        try
        {
            if (await IsGameRunningAsync())
            {
                NotStarted("The Sims 4 is running", "Close the game first: mods must never change while it runs. Nothing was changed.");
                return;
            }

            if (backupFirst && !await BackUpAsync())
            {
                return;
            }

            Phase = ApplyPhase.Moving;
            Heading = "Organizing…";
            Message = "Moving files into their new folders. This can't be stopped half-way, but Undo reverses it afterwards.";
            var total = plan.Operation.Steps.Count;
            var progress = new Progress<OperationProgress>(p =>
            {
                Progress = p.Total == 0 ? 1 : (double)p.Done / p.Total;
                ProgressText = $"{p.Done:N0} / {p.Total:N0} steps";
            });

            // Only the app closing cancels the batch (between steps): the journal leaves it ready to resume.
            var result = await journal.RunAsync(library, plan.Operation, progress, lifetime);
            if (result.Succeeded)
            {
                Phase = ApplyPhase.Done;
                Progress = 1;
                ProgressText = $"{total:N0} / {total:N0} steps";
                Heading = "Your Mods folder is organized";
                var moved = plan.Moves.Count switch
                {
                    0 => "",
                    1 => "1 file moved into its new folder.",
                    var n => $"{n:N0} files moved into their new folders.",
                };
                var trashed = plan.Trashed.Count switch
                {
                    0 => "",
                    1 => "1 unneeded file went to the app's trash.",
                    var n => $"{n:N0} unneeded files went to the app's trash.",
                };
                Message = string.Join(" ", new[] { moved, trashed, "Undo in the status bar or in History puts every file back where it was." }
                    .Where(s => s.Length > 0));
            }
            else
            {
                Phase = ApplyPhase.Stopped;
                Heading = "Organizing stopped part-way";
                Message = $"{result.Error} Some files moved, the rest didn't. Close this window and choose Retry or Roll back in the banner.";
            }
        }
        catch (OperationRefusedException e)
        {
            NotStarted("Organizing couldn't start", string.Join(" ", e.Reasons.Take(3)) + " Nothing was changed.");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The app is closing; the journal keeps an unfinished batch for the recovery banner.
        }
        catch (Exception e)
        {
            LogApplyFailed(logger, paths.Root, e);
            if (Phase == ApplyPhase.Moving)
            {
                Phase = ApplyPhase.Stopped;
                Heading = "Organizing stopped part-way";
                Message = $"Something went wrong: {e.Message} Close this window and choose what to do in the banner.";
            }
            else
            {
                NotStarted("Organizing couldn't start", $"Something went wrong: {e.Message} Nothing was changed.");
            }
        }
    }

    private async Task<bool> IsGameRunningAsync()
    {
        try
        {
            return await game.IsGameRunningAsync(lifetime);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false; // unknown: the journal checks again right before the first step, and refuses then
        }
    }

    /// <summary>The zip; false (and the phase says why) if it was cancelled or failed.</summary>
    private async Task<bool> BackUpAsync()
    {
        Phase = ApplyPhase.BackingUp;
        Heading = "Backing up Mods…";
        Message = "A zip of your whole Mods folder, in case you ever want this exact layout back. Nothing has changed yet.";
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        _backupCancel = cancel;
        var progress = new Progress<BackupProgress>(p =>
        {
            Progress = p.Fraction;
            ProgressText = $"{p.Fraction:P0} · {p.FilesDone:N0} / {p.FilesTotal:N0} files";
        });

        try
        {
            BackupPath = await ModsBackup.CreateAsync(paths, backups, time, progress, cancel.Token);
            if (cancel.IsCancellationRequested)
            {
                // Cancel pressed just as the zip was finished: the user still said stop, so nothing moves.
                NotStarted("Backup cancelled", $"The backup was already complete, so it was kept: {BackupPath}. Nothing was changed.");
                return false;
            }

            return true;
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
        {
            NotStarted("Backup cancelled", "The unfinished zip was removed. Nothing was changed.");
            return false;
        }
        catch (IOException e)
        {
            NotStarted("The backup failed", $"{e.Message} Nothing was changed. Go back to try again, or untick the backup.");
            return false;
        }
        finally
        {
            _backupCancel = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsBackingUp))]
    private void CancelBackup() => _backupCancel?.Cancel();

    /// <summary>Back to Ready, for another try from the preview.</summary>
    internal void Reset()
    {
        Phase = ApplyPhase.Ready;
        Heading = "";
        Message = "";
    }

    private void NotStarted(string heading, string message)
    {
        Phase = ApplyPhase.NotStarted;
        Heading = heading;
        Message = message;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Applying the organize plan to {Root} failed")]
    private static partial void LogApplyFailed(ILogger logger, string root, Exception exception);
}
