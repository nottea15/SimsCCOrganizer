using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Creators;

/// <summary>
/// Unattributed files that look like one creator's: a shared short prefix ("PC-*", "[ab] *"), or a shared
/// suggestion (all in folder "iStudy"). <see cref="RuleKind"/>/<see cref="RulePattern"/> is the rule that would
/// claim them ("Create rule"); <see cref="Suggestion"/> is who the detector thinks it might be.
/// </summary>
public sealed record UnknownCluster(
    string Label,
    IReadOnlyList<int> Files,
    CreatorRuleKind? RuleKind,
    string? RulePattern,
    string? Suggestion,
    int SuggestionPercent,
    CreatorSignal? SuggestionSignal,
    IReadOnlyList<FileClassification> Kinds);
