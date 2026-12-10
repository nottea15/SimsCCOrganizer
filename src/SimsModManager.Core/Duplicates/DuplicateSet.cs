using SimsModManager.Core.Data;

namespace SimsModManager.Core.Duplicates;

/// <summary>One group on the Duplicates screen. Every file appears in at most one set.</summary>
public sealed record DuplicateSet(DuplicateKind Kind, IReadOnlyList<IndexedFile> Files)
{
    /// <summary>What removing all but the largest copy would free.</summary>
    public long ReclaimableBytes => Files.Sum(f => f.SizeBytes) - Files.Max(f => f.SizeBytes);
}
