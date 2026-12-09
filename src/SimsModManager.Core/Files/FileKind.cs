namespace SimsModManager.Core.Files;

/// <summary>What a file is, judged from its extension. Content inspection refines it later.</summary>
public enum FileKind
{
    Other,
    Package,
    Script,
    TrayItem,
    Archive,
    Config,
    Junk,
}

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".package"] = FileKind.Package,
        [".ts4script"] = FileKind.Script,

        // Tray files: saved Sims, households, lots, rooms. They belong in Tray\, not Mods\.
        [".trayitem"] = FileKind.TrayItem,
        [".blueprint"] = FileKind.TrayItem,
        [".bpi"] = FileKind.TrayItem,
        [".householdbinary"] = FileKind.TrayItem,
        [".hhi"] = FileKind.TrayItem,
        [".sgi"] = FileKind.TrayItem,
        [".room"] = FileKind.TrayItem,
        [".rmi"] = FileKind.TrayItem,

        [".zip"] = FileKind.Archive,
        [".rar"] = FileKind.Archive,
        [".7z"] = FileKind.Archive,

        [".cfg"] = FileKind.Config,

        [".txt"] = FileKind.Junk,
        [".html"] = FileKind.Junk,
        [".htm"] = FileKind.Junk,
        [".url"] = FileKind.Junk,
        [".jpg"] = FileKind.Junk,
        [".jpeg"] = FileKind.Junk,
        [".png"] = FileKind.Junk,
        [".db"] = FileKind.Junk,
        [".ini"] = FileKind.Junk,
    };

    public static FileKind FromPath(string path) =>
        ByExtension.TryGetValue(Path.GetExtension(path), out var kind) ? kind : FileKind.Other;
}
