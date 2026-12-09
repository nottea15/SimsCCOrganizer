namespace SimsModManager.Core.Operations;

/// <summary>Where the journal keeps files it takes out of the Sims 4 folder. Tests point it at a temp directory.</summary>
public sealed record JournalOptions(string TrashRoot)
{
    /// <summary>Held open while a batch runs, so two copies of the app never work on the journal at once. In the trash folder (the app's own).</summary>
    public string LockPath => Path.Combine(TrashRoot, "journal.lock");

    /// <summary>%LocalAppData%\SimsModManager\trash</summary>
    public static JournalOptions Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.AppDataFolderName, "trash"));
}
