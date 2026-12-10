using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;

namespace SimsModManager.Core.Duplicates;

/// <summary>Turns the user's choices into one trash batch: in every set, all files but the kept one go.</summary>
public static class DuplicatePlanner
{
    public static OperationPlan Trash(IReadOnlyList<DuplicateChoice> choices)
    {
        var steps = new List<PlannedStep>();
        var seen = new HashSet<long>();
        foreach (var choice in choices)
        {
            if (!choice.Set.Files.Any(f => f.Id == choice.Keep.Id))
            {
                // A keep that isn't in its set would trash every copy: refuse instead of guessing.
                throw new ArgumentException($"\"{choice.Keep.RelativePath}\" is not in the set it should be kept from.", nameof(choices));
            }

            steps.AddRange(choice.Set.Files
                .Where(f => f.Id != choice.Keep.Id && seen.Add(f.Id))
                .Select(f => new PlannedStep(StepAction.Trash, GamePaths.RootRelative(f.RelativePath, f.Disabled))));
        }

        var description = (choices.Count, steps.Count) switch
        {
            (1, 1) => $"Trashed 1 extra copy of {Path.GetFileNameWithoutExtension(choices[0].Keep.RelativePath)}",
            (1, var n) => $"Trashed {n:N0} extra copies of {Path.GetFileNameWithoutExtension(choices[0].Keep.RelativePath)}",
            (_, 1) => "Trashed 1 extra copy",
            (_, var n) => $"Trashed {n:N0} extra copies",
        };

        return new OperationPlan(OperationKind.Trash, description, steps);
    }
}
