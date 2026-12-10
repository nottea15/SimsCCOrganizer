using SimsModManager.Core;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.ScanCli;

// scancli scan <Sims4-or-Mods-folder> [--all] [--db <index.db>]
// scancli details <file-or-folder>
// scancli organize <Sims4-or-Mods-folder> [--template "{Category}/{Creator}"]
// Read-only towards the Mods folder: it scans and prints a report, never changes a game file.
// With --db, the scan is incremental: results go into that SQLite index and unchanged files are skipped.
// "details" prints what the library's details panel reads on demand (in-game name, thumbnail) for each package.
// "organize" is a dry run: it prints what organizing would move, and whether the plan keeps the rules; it moves nothing.
if (args.Length >= 2 && args[0] == "details")
{
    return await DetailsReport.PrintAsync(Console.Out, args[1]);
}

if (args.Length < 2 || args[0] is not ("scan" or "organize"))
{
    Console.Error.WriteLine("usage: scancli scan <path to 'The Sims 4' or its Mods folder> [--all] [--db <index.db>]");
    Console.Error.WriteLine("       scancli details <.package file or folder>");
    Console.Error.WriteLine("       scancli organize <path to 'The Sims 4' or its Mods folder> [--template \"{Category}/{Creator}\"]");
    return 1;
}

var paths = GamePaths.FromUserSelection(args[1]);
var showAll = args.Contains("--all");
var dbIndex = Array.IndexOf(args, "--db");
if (dbIndex >= 0 && (dbIndex + 1 >= args.Length || args[dbIndex + 1].StartsWith("--", StringComparison.Ordinal)))
{
    Console.Error.WriteLine("--db needs a file path, e.g. --db D:\\SimsSandbox\\index.db");
    return 1;
}

var dbPath = dbIndex >= 0 ? args[dbIndex + 1] : null;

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
    if (args[0] == "organize")
    {
        var templateIndex = Array.IndexOf(args, "--template");
        var pattern = templateIndex >= 0 && templateIndex + 1 < args.Length ? args[templateIndex + 1] : null;
        return await OrganizeReport.PrintAsync(Console.Out, paths, pattern, progress, cts.Token);
    }

    if (dbPath is null)
    {
        var result = await ModScanner.ScanAsync(paths, progress: progress, ct: cts.Token);
        progress.Clear();
        ScanReport.Print(Console.Out, result, showAll);
    }
    else
    {
        using var database = new Database(dbPath);
        await database.InitializeAsync(cts.Token);
        var files = new FileRepository(database);
        var indexer = new LibraryIndexer(new LibraryRepository(database), files);

        var result = await indexer.IndexAsync(paths, progress: progress, ct: cts.Token);
        progress.Clear();
        await IndexReport.PrintAsync(Console.Out, result, files, showAll, cts.Token);
    }

    return 0;
}
catch (OperationCanceledException)
{
    progress.Clear();
    Console.Error.WriteLine($"{ProductInfo.Name}: scan cancelled.");
    return 130;
}
