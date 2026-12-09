using SimsModManager.Core;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.ScanCli;

// scancli scan <Sims4-or-Mods-folder> [--all]
// Read-only: scans and prints a report. Never changes a file.
if (args.Length < 2 || args[0] != "scan")
{
    Console.Error.WriteLine("usage: scancli scan <path to 'The Sims 4' or its Mods folder> [--all]");
    return 1;
}

var paths = GamePaths.FromUserSelection(args[1]);
var showAll = args.Contains("--all");

if (!Directory.Exists(paths.Mods))
{
    Console.Error.WriteLine($"No Mods folder found at {paths.Mods}");
    return 2;
}

// Ctrl+C cancels the scan cleanly through the CancellationToken instead of killing the process.
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var progress = new ConsoleProgress();
try
{
    var result = await ModScanner.ScanAsync(paths, progress: progress, ct: cts.Token);
    progress.Clear();
    ScanReport.Print(Console.Out, result, showAll);
    return 0;
}
catch (OperationCanceledException)
{
    progress.Clear();
    Console.Error.WriteLine($"{ProductInfo.Name}: scan cancelled.");
    return 130;
}
