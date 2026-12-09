namespace SimsModManager.Core.Operations;

/// <summary>
/// A batch of steps, ready for the journal to check and run. Built by a planner (pure: it decides, it doesn't touch
/// files). <paramref name="Description"/> is what History and the "Undo" link show ("Disabled 3 items").
/// </summary>
public sealed record OperationPlan(OperationKind Kind, string Description, IReadOnlyList<PlannedStep> Steps, long? UndoOf = null)
{
    /// <summary>How many files the plan moves (directory steps don't count).</summary>
    public int FileCount => Steps.Count(s => s.Action is StepAction.Move or StepAction.Trash);
}
