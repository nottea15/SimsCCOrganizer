using System.Collections.Frozen;

namespace SimsModManager.Core.Packages;

/// <summary>
/// What's inside a .package, read from its index (cheap) plus a few CAS parts (for body types).
/// Enough to classify the file and to detect TGI conflicts between packages.
/// </summary>
public sealed record PackageSummary(
    int ResourceCount,
    FrozenDictionary<uint, int> CountsByType,
    IReadOnlyList<Tgi> Keys,
    FrozenDictionary<int, int> BodyTypeCounts)
{
    public int CountOf(uint type) => CountsByType.GetValueOrDefault(type);

    public int CasPartCount => CountOf(ResourceTypes.CasPart);
    public int ObjectCount => CountOf(ResourceTypes.ObjectDefinition) + CountOf(ResourceTypes.ObjectCatalog);
    public int ClipCount => CountOf(ResourceTypes.Clip);
    public int TuningCount => CountsByType.Where(kv => ResourceTypes.IsTuning(kv.Key)).Sum(kv => kv.Value);

    /// <summary>The most common CAS body type, or null if none could be read.</summary>
    public int? DominantBodyType => BodyTypeCounts.Count == 0
        ? null
        : BodyTypeCounts.MaxBy(kv => kv.Value).Key;
}
