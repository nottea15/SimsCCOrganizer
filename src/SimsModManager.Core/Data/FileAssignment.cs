namespace SimsModManager.Core.Data;

/// <summary>
/// What one "Move to…" or "Move to Unknown" changed (<see cref="CreatorRepository.AssignFilesAsync"/>,
/// <see cref="CreatorRepository.MoveToUnknownAsync"/>), so <see cref="CreatorRepository.RestoreFilesAsync"/> can put
/// it back exactly.
/// </summary>
/// <param name="Creator">The creator the files were moved to; empty for "Move to Unknown".</param>
/// <param name="Previous">Each file name, with the creator it was moved to before (null: none, the detector decided).</param>
/// <param name="CreatedCreator">The move created the creator: undo removes it again.</param>
/// <param name="WasIgnored">The creator's name was on the "Not a creator" list: undo puts it back there.</param>
public sealed record FileAssignment(
    string Creator, IReadOnlyDictionary<string, string?> Previous, bool CreatedCreator, bool WasIgnored)
{
    /// <summary>The file names that were moved to Unknown before this change: undo moves them there again.</summary>
    public IReadOnlyList<string> WasUnknown { get; init; } = [];
}
