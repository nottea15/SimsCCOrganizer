namespace SimsModManager.App.Services;

/// <summary>Hands things to the operating system: show a file in Explorer, put text on the clipboard.</summary>
public interface ISystemShell
{
    /// <summary>Opens Explorer with the file selected. Returns false if it couldn't be started.</summary>
    bool RevealInExplorer(string fullPath);

    Task CopyTextAsync(string text);
}
