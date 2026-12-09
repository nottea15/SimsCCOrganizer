using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SimsModManager.App.Services;

/// <summary>Opens dialogs on the main window. <paramref name="owner"/> is asked each time because the
/// window is created after the services.</summary>
public sealed class DialogService(Func<TopLevel?> owner) : IDialogService
{
    public async Task<string?> PickFolderAsync(string title, string? suggestedPath)
    {
        if (owner() is not { } topLevel)
        {
            return null;
        }

        var storage = topLevel.StorageProvider;
        using var start = !string.IsNullOrWhiteSpace(suggestedPath) && Directory.Exists(suggestedPath)
            ? await storage.TryGetFolderFromPathAsync(suggestedPath)
            : null;

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });

        try
        {
            // TryGetLocalPath is null for non-file locations (e.g. a phone exposed over MTP): nothing we can scan.
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        }
        finally
        {
            foreach (var folder in folders)
            {
                folder.Dispose();
            }
        }
    }
}
