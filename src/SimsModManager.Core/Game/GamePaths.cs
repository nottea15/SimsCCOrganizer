namespace SimsModManager.Core.Game;

/// <summary>
/// The locations inside a "The Sims 4" user folder. Everything that touches the game folder gets one of
/// these instead of building paths itself, so dev/test code can point at a sandbox (CLAUDE.md rule 1).
/// </summary>
public sealed record GamePaths(string Root)
{
    public string Mods => Path.Combine(Root, "Mods");

    /// <summary>
    /// Where disabled files go: the same relative path as under Mods, mirrored. The game only loads Mods, so a
    /// file here is invisible to it but one move away from being enabled again.
    /// </summary>
    public string ModsDisabled => Path.Combine(Root, DisabledFolderName);

    public const string DisabledFolderName = "Mods_Disabled";

    public string Tray => Path.Combine(Root, "Tray");
    public string ResourceCfg => Path.Combine(Mods, "Resource.cfg");
    public string GameVersionFile => Path.Combine(Root, "GameVersion.txt");
    public string LocalThumbCache => Path.Combine(Root, "localthumbcache.package");

    /// <summary>
    /// The game creates Mods on its first start, so a folder without one is either the wrong folder or a game
    /// that has never run. Either way there's nothing to scan.
    /// </summary>
    public bool HasModsFolder() => Directory.Exists(Mods);

    /// <summary>The folder an indexed file's relative path is relative to: Mods, or Mods_Disabled.</summary>
    public string FolderFor(bool disabled) => disabled ? ModsDisabled : Mods;

    /// <summary>The same file's path relative to <see cref="Root"/> ("Mods\CC\a.package"), as the journal stores it.</summary>
    public static string RootRelative(string relativePath, bool disabled) =>
        Path.Combine(disabled ? DisabledFolderName : "Mods", relativePath);

    /// <summary>
    /// The reverse of <see cref="RootRelative"/>: splits "Mods_Disabled\CC\a.package" into ("CC\a.package", true).
    /// False for anything outside the two indexed folders (Tray, localthumbcache.package, the folders themselves).
    /// </summary>
    public static bool TrySplitIndexed(string rootRelative, out string relativePath, out bool disabled)
    {
        foreach (var (folder, isDisabled) in new[] { ("Mods", false), (DisabledFolderName, true) })
        {
            if (rootRelative.Length > folder.Length + 1
                && rootRelative.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                && rootRelative[folder.Length] is '\\' or '/')
            {
                relativePath = rootRelative[(folder.Length + 1)..];
                disabled = isDisabled;
                return true;
            }
        }

        relativePath = "";
        disabled = false;
        return false;
    }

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
