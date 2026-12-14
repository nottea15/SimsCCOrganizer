namespace SimsModManager.Core.Creators;

/// <summary>
/// What the user has taught the detector: their rules (aliases included) and the creators they confirmed. A
/// confirmed name counts as evidence wherever it shows up, so the dictionary of creators grows with every review.
/// </summary>
public sealed record CreatorRuleSet(IReadOnlyList<CreatorRule> Rules, IReadOnlyList<string> KnownCreators)
{
    public static CreatorRuleSet Empty { get; } = new([], []);

    /// <summary>
    /// Names the user marked "Not a creator": never a detected creator again. The user's own rules still win, so a
    /// rule pointing at one of these names works (and saving one takes the name off this list).
    /// </summary>
    public IReadOnlyList<string> NotCreators { get; init; } = [];

    /// <summary>
    /// File names the user moved to Unknown ("Move to Unknown" in the review): never given a creator, whatever their
    /// name, folder or zip says. Compared ignoring case, like <see cref="CreatorRuleKind.FileName"/> rules.
    /// </summary>
    public IReadOnlyList<string> UnknownFiles { get; init; } = [];
}
