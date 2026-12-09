namespace SimsModManager.App.Services;

/// <summary>
/// System dialogs for ViewModels. They need a window to attach to, and ViewModels must not know about windows
/// (CLAUDE.md rule 9), so the view-facing part lives behind this interface. Tests substitute it.
/// </summary>
public interface IDialogService
{
    /// <summary>Shows the OS folder picker. Returns the chosen folder's path, or null if the user cancelled.</summary>
    Task<string?> PickFolderAsync(string title, string? suggestedPath);
}
