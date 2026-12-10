using SimsModManager.Core.Operations;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// The result of planning: the journal batch (<see cref="Operation"/>), the moves for the preview, and what the
/// validator found. A plan with violations is never executed (they mean a planner bug, not a user mistake).
/// </summary>
public sealed record OrganizePlan(OperationPlan Operation, IReadOnlyList<OrganizeMove> Moves, IReadOnlyList<PlanViolation> Violations)
{
    public bool IsExecutable => Violations.Count == 0;

    /// <summary>Moves whose name was taken at the destination (the preview's "name conflicts").</summary>
    public int RenamedCount => Moves.Count(m => m.Renamed);
}
