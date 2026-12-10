namespace SimsModManager.Core.Backups;

/// <summary>Where Mods backups go: an app-owned folder, never inside the Sims 4 folder.</summary>
public sealed record BackupOptions(string BackupsRoot)
{
    public static BackupOptions Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.AppDataFolderName, "backups"));
}
