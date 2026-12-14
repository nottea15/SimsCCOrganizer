namespace SimsModManager.App.ViewModels;

/// <summary>
/// The line above an opened creator's files in the review table: the tick-all box, the file filter and "Hide files".
/// A line of its own (not part of the creator's row) because the files are lines of the table's virtualized list too.
/// </summary>
public sealed class CreatorFilesHeader(CreatorRowViewModel row)
{
    public CreatorRowViewModel Row { get; } = row;
}
