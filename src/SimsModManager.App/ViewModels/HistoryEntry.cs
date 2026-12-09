using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Operations;

namespace SimsModManager.App.ViewModels;

public enum HistoryAction
{
    Undo,

    /// <summary>"Resume" an interrupted batch, or "Retry" a failed one: carry on from the first step not done.</summary>
    Resume,

    RollBack,

    /// <summary>"Keep as it is": accept a stopped batch's partial result.</summary>
    Abandon,
}

/// <summary>A button on a History row (or the recovery banner) was pressed for <paramref name="Operation"/>.</summary>
public sealed record HistoryRequest(HistoryAction Action, OperationRecord Operation);

/// <summary>One row of the History page: a batch, when it ran, how it ended, and what can still be done with it.</summary>
public sealed partial class HistoryEntry(OperationRecord record, string whenText, Action<HistoryRequest> request) : ViewModelBase
{
    public OperationRecord Record { get; } = record;
    public string Description => Record.Description;
    public string WhenText { get; } = whenText;
    public string FilesText => Record.Files == 1 ? "1 file" : $"{Record.Files.ToString("N0", CultureInfo.CurrentCulture)} files";

    public string StatusText => Record.Status switch
    {
        OperationStatus.Done when Record.UndoneBy is not null => "Undone",
        OperationStatus.Done => "Done",
        OperationStatus.Running => "Interrupted",
        OperationStatus.Failed => "Stopped part-way",
        OperationStatus.RollingBack => "Roll back didn't finish",
        OperationStatus.RolledBack => "Rolled back",
        OperationStatus.Abandoned => "Left part-way",
        _ => Record.Status.ToString(),
    };

    /// <summary>For the status pill's color: green when done, amber when it needs a decision, grey otherwise.</summary>
    public bool IsDone => Record.Status == OperationStatus.Done && Record.UndoneBy is null;

    public bool NeedsAttention => Record.NeedsAttention;
    public bool CanUndo => Record.CanUndo;
    public bool CanResume => Record.Status is OperationStatus.Running or OperationStatus.Failed;
    public bool CanAbandon => Record.CanAbandon;
    public string ResumeText => Record.Status == OperationStatus.Failed ? "Retry" : "Resume";
    public string RollBackText => Record.Status == OperationStatus.RollingBack ? "Continue roll back" : "Roll back";

    [RelayCommand]
    private void Undo() => request(new HistoryRequest(HistoryAction.Undo, Record));

    [RelayCommand]
    private void Resume() => request(new HistoryRequest(HistoryAction.Resume, Record));

    [RelayCommand]
    private void RollBack() => request(new HistoryRequest(HistoryAction.RollBack, Record));

    [RelayCommand]
    private void Abandon() => request(new HistoryRequest(HistoryAction.Abandon, Record));
}
