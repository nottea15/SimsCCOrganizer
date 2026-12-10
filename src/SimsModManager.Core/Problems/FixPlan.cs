using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;

namespace SimsModManager.Core.Problems;

/// <summary>
/// A "Fix all" batch, ready for the journal, with what it moves (for the preview) and what the Organize rules say
/// about it (<see cref="PlanValidator"/>). A plan with violations is a bug and is never run.
/// </summary>
public sealed record FixPlan(OperationPlan Operation, IReadOnlyList<FixMove> Moves, IReadOnlyList<PlanViolation> Violations)
{
    public bool IsExecutable => Violations.Count == 0 && Operation.FileCount > 0;
}
