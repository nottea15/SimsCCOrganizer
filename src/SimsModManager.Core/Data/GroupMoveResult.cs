namespace SimsModManager.Core.Data;

/// <summary>
/// What <see cref="CreatorRepository.MoveGroupsAsync"/> changed, so <see cref="CreatorRepository.UndoGroupsAsync"/>
/// can put back exactly that and nothing more.
/// </summary>
/// <param name="AddedRuleIds">Rules the move inserted (an identical rule that already existed is not listed).</param>
/// <param name="Assignments">The file-by-file moves (groups moved without a rule).</param>
/// <param name="NewCreators">Creators that were not confirmed before: undo takes them back off the list.</param>
/// <param name="WereIgnored">Names the move took off the "Not a creator" list: undo puts them back.</param>
/// <param name="WasUnknown">File names that were on the "Move to Unknown" list: undo puts them back there.</param>
public sealed record GroupMoveResult(
    IReadOnlyList<long> AddedRuleIds,
    IReadOnlyList<FileAssignment> Assignments,
    IReadOnlyList<string> NewCreators,
    IReadOnlyList<string> WereIgnored,
    IReadOnlyList<string> WasUnknown);
