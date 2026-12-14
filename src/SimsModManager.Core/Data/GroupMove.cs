using SimsModManager.Core.Creators;

namespace SimsModManager.Core.Data;

/// <summary>
/// One group of unknown files to move to a creator (the creator review's Unknown panel). With a rule
/// (<paramref name="RuleKind"/> and <paramref name="RulePattern"/>), the rule claims the files and later downloads;
/// without one, each file name is assigned on its own.
/// </summary>
public sealed record GroupMove(
    string Creator, IReadOnlyCollection<string> FileNames, CreatorRuleKind? RuleKind = null, string? RulePattern = null);
