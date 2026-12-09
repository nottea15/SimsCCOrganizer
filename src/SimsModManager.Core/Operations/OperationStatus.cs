namespace SimsModManager.Core.Operations;

/// <summary>Where a batch is in its life. Stored by name in <c>operations.status</c>.</summary>
/// <remarks>
/// A batch is persisted already <see cref="Running"/>, in the same transaction as all its steps: there is no
/// "planned but not started" state for crash recovery to puzzle over.
/// </remarks>
public enum OperationStatus
{
    /// <summary>Executing, or the app stopped while it was. Found at startup, it needs a decision: resume or roll back.</summary>
    Running,

    /// <summary>Every step succeeded (or had nothing to do).</summary>
    Done,

    /// <summary>A step failed and the batch stopped. Needs a decision: retry, roll back, or leave it as it is.</summary>
    Failed,

    /// <summary>Undoing its done steps in reverse order, or the app stopped while it was. Can only be continued.</summary>
    RollingBack,

    /// <summary>Every done step was reversed: the files are back where they were.</summary>
    RolledBack,

    /// <summary>The user chose to keep a failed batch's partial result. Nothing more will happen to it.</summary>
    Abandoned,
}
