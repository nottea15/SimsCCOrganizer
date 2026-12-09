namespace SimsModManager.Core.Operations;

/// <summary>A persisted step. Paths follow the convention of <see cref="PlannedStep"/>.</summary>
public sealed record JournalStep(long Id, int Seq, StepAction Action, string Source, string? Target, StepStatus Status, string? Error)
{
    /// <summary>
    /// The step that reverses this one. A trashed file comes back with a plain <see cref="StepAction.Move"/>.
    /// </summary>
    public PlannedStep Inverse() => Action switch
    {
        StepAction.Move or StepAction.Trash => new PlannedStep(StepAction.Move, Target ?? throw MissingTarget(), Source),
        StepAction.CreateDirectory => new PlannedStep(StepAction.DeleteDirectoryIfEmpty, Source),
        StepAction.DeleteDirectoryIfEmpty => new PlannedStep(StepAction.CreateDirectory, Source),
        _ => throw new InvalidOperationException($"Step {Id} has an unknown action {Action}."),
    };

    private InvalidOperationException MissingTarget() => new($"Step {Id} ({Action}) has no target.");
}
