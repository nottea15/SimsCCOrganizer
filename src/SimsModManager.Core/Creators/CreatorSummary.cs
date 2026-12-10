namespace SimsModManager.Core.Creators;

/// <summary>
/// One row of the creator review: a detected creator, how many files, from which sites, how sure on average, the
/// main reason ("patreon.com/simstrouble", "prefix PP_, pixelpeach_"), samples, and whether the user confirmed it.
/// </summary>
public sealed record CreatorSummary(
    string Name,
    string Key,
    IReadOnlyList<int> Files,
    double Confidence,
    IReadOnlyList<string> Sites,
    CreatorSignal BasisSignal,
    string Basis,
    IReadOnlyList<CreatorSample> Samples,
    bool IsConfirmed,
    string? PossibleDuplicateOf)
{
    /// <summary>The review's "Confirm all ≥ 85%" line.</summary>
    public const double HighConfidence = 0.85;

    public int Percent => (int)Math.Round(Confidence * 100, MidpointRounding.AwayFromZero);

    /// <summary>Not confirmed, and either not sure enough or perhaps the same creator as another row.</summary>
    public bool NeedsReview => !IsConfirmed && (Confidence < HighConfidence || PossibleDuplicateOf is not null);
}
