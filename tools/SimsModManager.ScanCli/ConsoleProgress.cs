using SimsModManager.Core.Scanning;

namespace SimsModManager.ScanCli;

/// <summary>Single-line progress on stderr (so stdout stays a clean report you can redirect to a file).</summary>
internal sealed class ConsoleProgress : IProgress<ScanProgress>
{
    private readonly Lock _gate = new();

    public void Report(ScanProgress value)
    {
        if (Console.IsErrorRedirected)
        {
            return; // "\r" redraws only make sense in a real terminal
        }

        lock (_gate)
        {
            var total = value.EnumerationComplete ? value.FilesFound.ToString("N0", Fmt.Culture) : $"{value.FilesFound.ToString("N0", Fmt.Culture)}+";
            Console.Error.Write($"\rScanning… {value.FilesInspected.ToString("N0", Fmt.Culture)} / {total} files   ");
        }
    }

    public void Clear()
    {
        if (Console.IsErrorRedirected)
        {
            return;
        }

        lock (_gate)
        {
            Console.Error.Write("\r" + new string(' ', 60) + "\r");
        }
    }
}
