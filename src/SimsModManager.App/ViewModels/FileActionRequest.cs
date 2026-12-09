namespace SimsModManager.App.ViewModels;

public enum FileAction
{
    Disable,
    Enable,

    /// <summary>"Delete": into the app's trash, from where Undo brings the files back.</summary>
    Trash,
}

/// <summary>
/// A pane asks the shell to change files. The panes only ask: the shell plans the batch, runs it through the
/// journal, and reloads the library afterwards.
/// </summary>
public sealed record FileActionRequest(FileAction Action, IReadOnlyList<LibraryItem> Items);
