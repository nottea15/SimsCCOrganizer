using SimsModManager.Core.Game;

namespace SimsModManager.Core.Operations;

/// <summary>
/// Turns a stored step path into an absolute one, and refuses anything outside the two places a step may touch:
/// the Sims 4 root (for relative paths) and the app's trash and merge archives (for absolute ones). This is the path-traversal guard:
/// "Mods\..\..\Windows" normalizes to a path outside the root and is rejected.
/// </summary>
internal sealed class JournalPaths(GamePaths game, string trashRoot, string mergeRoot)
{
    private readonly string _root = Path.GetFullPath(game.Root);
    private readonly string _trash = Path.GetFullPath(trashRoot);
    private readonly string _merges = Path.GetFullPath(mergeRoot);

    public string Resolve(string stored)
    {
        if (Path.IsPathRooted(stored))
        {
            var full = Path.GetFullPath(stored);
            return IsUnder(full, _trash) || IsUnder(full, _merges)
                ? full
                : throw new InvalidOperationException($"\"{stored}\" is outside the Sims 4 folder and the app's own folders.");
        }

        var resolved = Path.GetFullPath(Path.Combine(_root, stored));
        return IsUnder(resolved, _root)
            ? resolved
            : throw new InvalidOperationException($"\"{stored}\" points outside the Sims 4 folder.");
    }

    public string? ResolveOptional(string? stored) => stored is null ? null : Resolve(stored);

    /// <summary>Strictly below <paramref name="folder"/> (the folder itself never moves).</summary>
    private static bool IsUnder(string path, string folder)
    {
        var prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
