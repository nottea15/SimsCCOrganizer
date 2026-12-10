namespace SimsModManager.Core.Merging;

/// <summary>Where a merge or unmerge is: its stage, and how far through that stage (files or resources).</summary>
public sealed record MergeProgress(MergeStage Stage, int Done, int Total);
