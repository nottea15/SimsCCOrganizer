namespace SimsModManager.Core.Creators;

/// <summary>The creator review: one row per creator (most files first), clusters of unknown files, and the loose rest.</summary>
public sealed record CreatorReviewResult(
    IReadOnlyList<CreatorSummary> Creators,
    IReadOnlyList<UnknownCluster> Clusters,
    IReadOnlyList<int> LooseFiles,
    int UnknownFiles);
