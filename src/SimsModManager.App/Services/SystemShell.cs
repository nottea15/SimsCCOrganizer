using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Microsoft.Extensions.Logging;

namespace SimsModManager.App.Services;

/// <summary>
/// The real <see cref="ISystemShell"/>. Starting Explorer only shows a file; nothing is changed, so this doesn't
/// go through the operation journal.
/// </summary>
public sealed partial class SystemShell(Func<TopLevel?> mainWindow, ILogger<SystemShell> logger) : ISystemShell
{
    public bool RevealInExplorer(string fullPath)
    {
        try
        {
            // "/select," opens the containing folder with the file highlighted. Quotes keep paths with spaces whole.
            var start = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"")
                : new ProcessStartInfo(Path.GetDirectoryName(fullPath) ?? fullPath) { UseShellExecute = true };
            using var process = Process.Start(start);
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            LogRevealFailed(logger, fullPath, e);
            return false;
        }
    }

    public async Task CopyTextAsync(string text)
    {
        if (mainWindow()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't open Explorer at {Path}")]
    private static partial void LogRevealFailed(ILogger logger, string path, Exception exception);
}
