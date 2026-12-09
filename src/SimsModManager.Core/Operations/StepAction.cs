namespace SimsModManager.Core.Operations;

/// <summary>
/// One kind of file-system change. Each has an inverse (see <see cref="JournalStep.Inverse"/>), which is what
/// makes every batch undoable. There is deliberately no "delete" (CLAUDE.md rule 2).
/// </summary>
public enum StepAction
{
    /// <summary>Moves a file from <c>Source</c> to <c>Target</c>. Inverse: the opposite move.</summary>
    Move,

    /// <summary>Moves a file into the app's trash (<c>Target</c> is chosen when the batch is persisted). Inverse: a move back.</summary>
    Trash,

    /// <summary>Creates the directory <c>Source</c>. Inverse: <see cref="DeleteDirectoryIfEmpty"/>.</summary>
    CreateDirectory,

    /// <summary>Removes the directory <c>Source</c> if it is empty, and does nothing otherwise. Inverse: <see cref="CreateDirectory"/>.</summary>
    DeleteDirectoryIfEmpty,
}
