using LlamaLogic.Packages;

namespace SimsModManager.Core.Packages;

/// <summary>
/// The single place that knows which Sims 4 resource types matter to us (CLAUDE.md rule 12).
/// IDs come from LlamaLogic.Packages' <see cref="ResourceType"/> enum (v5.3.0), which is maintained
/// against the game's own type list. Values noted for reference so the docs stay checkable.
/// </summary>
public static class ResourceTypes
{
    public const uint CasPart = (uint)ResourceType.CASPart;                       // 0x034AEECB
    public const uint ObjectDefinition = (uint)ResourceType.ObjectDefinition;     // 0xC0DB5AE7
    public const uint ObjectCatalog = (uint)ResourceType.ObjectCatalog;           // 0x319E4F1D
    public const uint StringTable = (uint)ResourceType.StringTable;               // 0x220557DA
    public const uint Clip = (uint)ResourceType.Clip;                             // 0x6B20C4F3
    public const uint CasPartThumbnail = (uint)ResourceType.CASPartThumbnail;     // 0x3C1AF1F2
    public const uint BuyBuildThumbnail = (uint)ResourceType.BuyBuildThumbnail;   // 0x3C2A8647
    public const uint BodyPartThumbnail = (uint)ResourceType.BodyPartThumbnail;   // 0x5B282D45
    public const uint SimData = (uint)ResourceType.SimData;                       // 0x545AC67A
    public const uint CombinedTuning = (uint)ResourceType.CombinedTuning;         // 0x62E94D38

    /// <summary>Written by Sims 4 Studio into merged packages (lists the original files, for unmerging).
    /// Always the same key; the game never reads it.</summary>
    public const uint S4sMergedPackageManifest = (uint)ResourceType.S4sMergedPackageManifest; // 0x7FB6AD8A

    private static readonly HashSet<uint> TuningTypes = BuildTuningSet();

    /// <summary>
    /// Types that never count as conflicts when two packages share a key:
    /// string tables (many creators legitimately share them; the game merges them) and tool metadata the
    /// game never reads (identical keys in every package a tool touched, e.g. Sims 4 Studio merge manifests).
    /// </summary>
    public static IReadOnlyList<uint> IgnoredForConflicts { get; } = [StringTable, S4sMergedPackageManifest];

    public static bool IsIgnoredForConflicts(uint type) => IgnoredForConflicts.Contains(type);

    /// <summary>True for any XML tuning type (the library names all of them "…Tuning"), plus SimData,
    /// which always accompanies tuning. A package made only of these is a gameplay/tuning mod.</summary>
    public static bool IsTuning(uint type) => TuningTypes.Contains(type);

    public static bool IsThumbnail(uint type) =>
        type is CasPartThumbnail or BuyBuildThumbnail or BodyPartThumbnail;

    /// <summary>Human-readable name for reports and the "package contents" table; hex if unknown.</summary>
    public static string NameOf(uint type) =>
        Enum.IsDefined(typeof(ResourceType), type) ? ((ResourceType)type).ToString() : $"0x{type:X8}";

    private static HashSet<uint> BuildTuningSet()
    {
        var set = new HashSet<uint> { SimData };
        foreach (var value in Enum.GetValues<ResourceType>())
        {
            if (value.ToString().EndsWith("Tuning", StringComparison.Ordinal))
            {
                set.Add((uint)value);
            }
        }

        return set;
    }
}
