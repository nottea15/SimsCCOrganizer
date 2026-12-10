namespace SimsModManager.Core.Operations;

/// <summary>Where the journal keeps files it takes out of the Sims 4 folder. Tests point it at a temp directory.</summary>
public sealed record JournalOptions(string TrashRoot)
{
    /// <summary>
    /// The app's merge archives (%LocalAppData%\SimsModManager\merges, beside the trash): each merge's originals zip,
    /// its manifest, and the staging files a merge or unmerge moves into Mods. The only other place outside the Sims 4
    /// folder a step may use. Kept apart from the trash so emptying the trash never loses what an unmerge needs.
    /// </summary>
    public string MergeRoot { get; init; } = Path.GetFullPath(Path.Combine(TrashRoot, "..", "merges"));

    /// <summary>Held open while a batch runs, so two copies of the app never work on the journal at once. In the trash folder (the app's own).</summary>
    public string LockPath => Path.Combine(TrashRoot, "journal.lock");

    /// <summary>%LocalAppData%\SimsModManager\trash</summary>
    public static JournalOptions Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.AppDataFolderName, "trash"));
}
