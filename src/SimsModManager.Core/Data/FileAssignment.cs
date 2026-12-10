namespace SimsModManager.Core.Data;

/// <summary>
/// What one "Move to…" changed (<see cref="CreatorRepository.AssignFilesAsync"/>), so
/// <see cref="CreatorRepository.RestoreFilesAsync"/> can put it back exactly.
/// </summary>
/// <param name="Creator">The creator the files were moved to.</param>
/// <param name="Previous">Each file name, with the creator it was moved to before (null: none, the detector decided).</param>
/// <param name="CreatedCreator">The move created the creator: undo removes it again.</param>
/// <param name="WasIgnored">The creator's name was on the "Not a creator" list: undo puts it back there.</param>
public sealed record FileAssignment(
    string Creator, IReadOnlyDictionary<string, string?> Previous, bool CreatedCreator, bool WasIgnored);
