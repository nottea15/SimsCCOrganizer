namespace SimsModManager.Core.Game;

/// <summary>
/// The locations inside a "The Sims 4" user folder. Everything that touches the game folder gets one of
/// these instead of building paths itself, so dev/test code can point at a sandbox (CLAUDE.md rule 1).
/// </summary>
public sealed record GamePaths(string Root)
{
    public string Mods => Path.Combine(Root, "Mods");
    public string Tray => Path.Combine(Root, "Tray");
    public string ResourceCfg => Path.Combine(Mods, "Resource.cfg");
    public string GameVersionFile => Path.Combine(Root, "GameVersion.txt");
    public string LocalThumbCache => Path.Combine(Root, "localthumbcache.package");

    /// <summary>
    /// The game creates Mods on its first start, so a folder without one is either the wrong folder or a game
    /// that has never run. Either way there's nothing to scan.
    /// </summary>
    public bool HasModsFolder() => Directory.Exists(Mods);

    /// <summary>
    /// The default location: Documents\Electronic Arts\The Sims 4. Uses the shell's Documents folder, so a
    /// redirected (e.g. OneDrive) Documents folder is handled. Returns null if it doesn't exist.
    /// </summary>
    public static GamePaths? TryGetDefault()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents))
        {
            return null;
        }

        var root = Path.Combine(documents, "Electronic Arts", "The Sims 4");
        return Directory.Exists(root) ? new GamePaths(root) : null;
    }

    /// <summary>
    /// Accepts either the "The Sims 4" folder or its Mods folder (users pick either), and normalizes to the root.
    /// </summary>
    public static GamePaths FromUserSelection(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(Path.GetFileName(full), "Mods", StringComparison.OrdinalIgnoreCase)
            ? new GamePaths(Path.GetDirectoryName(full) ?? full)
            : new GamePaths(full);
    }
}
