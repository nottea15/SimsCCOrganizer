namespace SimsModManager.Core.Creators;

/// <summary>One clue and what it showed, e.g. (SourceUrl, "patreon.com/simstrouble") or (Folder, "simsTrouble").</summary>
public sealed record CreatorEvidence(CreatorSignal Signal, string Detail);

/// <summary>
/// Who most likely made a file, how sure the detector is (0–1) and why. Below
/// <see cref="CreatorDetector.Threshold"/> it is only a suggestion: the file counts as "Unknown creator".
/// </summary>
public sealed record CreatorMatch(string Name, double Confidence, IReadOnlyList<CreatorEvidence> Evidence)
{
    /// <summary>Case-insensitive identity: "simsTrouble" and "SimsTrouble" are the same creator.</summary>
    public string Key { get; } = CreatorNames.KeyOf(Name);

    public bool IsConfident => Confidence >= CreatorDetector.Threshold;

    /// <summary>"92%": the way the UI shows it.</summary>
    public int Percent => (int)Math.Round(Confidence * 100, MidpointRounding.AwayFromZero);
}
