using System.IO.Compression;

namespace SimsModManager.Core.Scripts;

/// <summary>What's inside a .ts4script (a ZIP of compiled Python).</summary>
public sealed record ScriptSummary(int EntryCount, IReadOnlyList<string> TopLevelModules);

/// <summary>
/// Lists a .ts4script's entries. We only read the ZIP directory: nothing is ever extracted or executed
/// (CLAUDE.md rule 5). Throws <see cref="InvalidDataException"/> for files that aren't valid ZIPs.
/// </summary>
public static class ScriptInspector
{
    public static ScriptSummary Inspect(string path)
    {
        // FileShare.Delete: the journal can move the file while it is being listed (see PackageFile).
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

        var modules = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            var slash = name.IndexOf('/', StringComparison.Ordinal);
            var top = slash >= 0 ? name[..slash] : Path.GetFileNameWithoutExtension(name);
            if (top.Length > 0)
            {
                modules.Add(top);
            }
        }

        return new ScriptSummary(zip.Entries.Count, [.. modules]);
    }
}
