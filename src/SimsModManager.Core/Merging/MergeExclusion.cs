using SimsModManager.Core.Data;

namespace SimsModManager.Core.Merging;

public sealed record MergeExclusion(IndexedFile File, MergeExclusionReason Reason);
