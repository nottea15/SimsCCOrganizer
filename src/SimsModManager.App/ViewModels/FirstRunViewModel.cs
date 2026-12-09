using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.App.Services;
using SimsModManager.Core.Game;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The welcome screen: pick the Sims 4 folder, then start the first scan. Checks the folder before handing it
/// to <paramref name="startScan"/>, which the shell provides.
/// </summary>
public sealed partial class FirstRunViewModel(IDialogService dialogs, Func<GamePaths, Task> startScan) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial string FolderPath { get; set; } = "";

    /// <summary>Why the folder can't be used (shown in red under the path).</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>Neutral information, e.g. that the last scan was cancelled.</summary>
    [ObservableProperty]
    public partial string? Notice { get; set; }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var chosen = await dialogs.PickFolderAsync("Choose your Sims 4 folder", FolderPath);
        if (chosen is not null)
        {
            FolderPath = chosen;
            Error = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        var paths = Check(FolderPath, out var error);
        Error = error;
        if (paths is not null)
        {
            Notice = null;
            await startScan(paths);
        }
    }

    private bool CanScan() => !string.IsNullOrWhiteSpace(FolderPath);

    /// <summary>Returns the folder as game paths, or null with a message the user can act on.</summary>
    internal static GamePaths? Check(string folderPath, out string? error)
    {
        GamePaths paths;
        try
        {
            paths = GamePaths.FromUserSelection(folderPath.Trim().Trim('"'));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "That isn't a folder path. Use Browse… to pick the folder.";
            return null;
        }

        if (!Directory.Exists(paths.Root))
        {
            error = "That folder doesn't exist.";
            return null;
        }

        if (!paths.HasModsFolder())
        {
            error = $"There's no Mods folder in {paths.Root}. Pick your \"The Sims 4\" folder (usually Documents\\Electronic Arts\\The Sims 4) or the Mods folder inside it.";
            return null;
        }

        error = null;
        return paths;
    }
}
