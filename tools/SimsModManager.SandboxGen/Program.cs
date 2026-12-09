using SimsModManager.Core.Game;
using SimsModManager.SandboxGen;

// sandboxgen create <dir> [--bulk N]   → <dir>\The Sims 4\ with a messy Mods folder
// sandboxgen reset  <dir> [--bulk N]   → delete (only if SandboxGen made it) and recreate
// sandboxgen delete <dir>
if (args.Length < 2 || args[0] is not ("create" or "reset" or "delete"))
{
    Console.Error.WriteLine("usage: sandboxgen create|reset|delete <target-dir> [--bulk N]   (default N = 300)");
    return 1;
}

var command = args[0];
var target = Path.GetFullPath(args[1]);
var bulkIndex = Array.IndexOf(args, "--bulk");
var bulk = bulkIndex >= 0 && bulkIndex + 1 < args.Length ? int.Parse(args[bulkIndex + 1], System.Globalization.CultureInfo.InvariantCulture) : 300;

// Safety net (CLAUDE.md rule 1): never generate into, or delete from, a real game folder. The name check
// catches the obvious case; comparing against the real default folder (after resolving a junction/symlink)
// catches a link that points into it.
var realGame = GamePaths.TryGetDefault()?.Root;
var resolvedTarget = ResolveLinks(target);
if (target.Contains("Electronic Arts", StringComparison.OrdinalIgnoreCase)
    || resolvedTarget.Contains("Electronic Arts", StringComparison.OrdinalIgnoreCase)
    || (realGame is not null && IsSameOrInside(resolvedTarget, ResolveLinks(Path.GetDirectoryName(realGame) ?? realGame))))
{
    Console.Error.WriteLine("Refusing to touch this path: it is (or is inside) a real Sims 4 folder.");
    return 2;
}

var sandboxRoot = Path.Combine(target, "The Sims 4");
if (command is "reset" or "delete")
{
    if (Directory.Exists(sandboxRoot) && !SandboxGenerator.TryDelete(target))
    {
        Console.Error.WriteLine($"'{sandboxRoot}' exists but wasn't created by SandboxGen (no {SandboxGenerator.MarkerFileName}); not deleting it.");
        return 3;
    }

    if (command == "delete")
    {
        Console.WriteLine($"Deleted {sandboxRoot}");
        return 0;
    }
}
else if (Directory.Exists(sandboxRoot))
{
    Console.Error.WriteLine($"'{sandboxRoot}' already exists. Use 'reset' to recreate it.");
    return 3;
}

var root = await SandboxGenerator.CreateAsync(target, bulk);
var count = Directory.EnumerateFiles(Path.Combine(root, "Mods"), "*", SearchOption.AllDirectories).Count();
Console.WriteLine($"Sandbox ready: {root}  ({count} files in Mods)");
return 0;

// If the target folder is a junction/symlink, returns where it really points. Defence in depth only: what
// actually protects real folders is that 'create' refuses existing folders and deletes need the marker file.
static string ResolveLinks(string path)
{
    var full = Path.GetFullPath(path);
    return Directory.Exists(full)
        ? new DirectoryInfo(full).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full
        : full;
}

static bool IsSameOrInside(string path, string folder)
{
    var relative = Path.GetRelativePath(folder, path);
    return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
}
