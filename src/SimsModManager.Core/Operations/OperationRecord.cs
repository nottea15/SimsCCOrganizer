namespace SimsModManager.Core.Operations;

/// <summary>
/// A persisted batch, as History lists it. <paramref name="Files"/> counts its file steps; <paramref name="UndoneBy"/> is
/// the id of the Undo batch that reversed it (finished, or still running or waiting for a decision). An undo that was
/// rolled back or left part-way doesn't count, so the original can be undone again.
/// </summary>
public sealed record OperationRecord(
    long Id,
    long LibraryId,
    OperationKind Kind,
    string Description,
    OperationStatus Status,
    long? UndoOf,
    DateTime CreatedUtc,
    DateTime? FinishedUtc,
    int Files,
    long? UndoneBy)
{
    /// <summary>
    /// The batch needs the user to decide something: it was interrupted, a step failed, or a roll back didn't finish.
    /// </summary>
    public bool NeedsAttention => Status is OperationStatus.Running or OperationStatus.Failed or OperationStatus.RollingBack;

    /// <summary>A finished batch that hasn't been undone. Undo batches themselves can't be undone.</summary>
    public bool CanUndo => Status == OperationStatus.Done && Kind != OperationKind.Undo && UndoneBy is null;

    /// <summary>"Keep as it is": for an interrupted or failed batch. A roll back in progress can only be continued.</summary>
    public bool CanAbandon => Status is OperationStatus.Running or OperationStatus.Failed;
}
