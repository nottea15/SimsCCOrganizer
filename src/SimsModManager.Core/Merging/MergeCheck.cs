using SimsModManager.Core.Data;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Merging;

/// <summary>
/// What a merge of a selection would do, before anything is written: the packages that go in, the ones that stay
/// out and why, the resources they share, and the total size against <see cref="MergeLimits.MaxBytes"/>.
/// <see cref="Keys"/> holds each included package's resource keys, read from the files (not the index), so the
/// merge copies exactly what the check counted.
/// </summary>
public sealed record MergeCheck(
    IReadOnlyList<IndexedFile> Included,
    IReadOnlyList<MergeExclusion> Excluded,
    IReadOnlyList<MergeCollision> Collisions,
    CollisionPolicy Policy,
    IReadOnlyDictionary<long, IReadOnlyList<Tgi>> Keys)
{
    public long TotalBytes => Included.Sum(f => f.SizeBytes);

    public bool IsTooBig => TotalBytes > MergeLimits.MaxBytes;

    /// <summary>Two packages at least, under the size limit.</summary>
    public bool CanMerge => Included.Count >= 2 && !IsTooBig;
}
