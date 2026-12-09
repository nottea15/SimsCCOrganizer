namespace SimsModManager.Core.Classification;

/// <summary>Top-level category shown in the sidebar and used in folder templates.</summary>
public enum Category
{
    Unknown,
    CreateASim,
    BuildBuy,
    ScriptMod,
    Tuning,
    PoseAnimation,
    TrayItem,
    Archive,
    Config,
    Junk,
    Corrupt,
}

/// <summary>Create-a-Sim subcategory, derived from the CAS part's body type.</summary>
public enum CasSubcategory
{
    Other,
    Hair,
    Hat,
    Top,
    Bottom,
    FullBody,
    Shoes,
    Accessory,
    FacialHair,
    Makeup,
    Eyebrows,
    Eyes,
    SkinDetail,
    Tattoo,
}

[Flags]
public enum ClassificationHints
{
    None = 0,

    /// <summary>The package contains several significant content kinds (e.g. CAS + tuning).</summary>
    Mixed = 1 << 0,

    /// <summary>The package has no resources at all.</summary>
    Empty = 1 << 1,
}

/// <summary>Result of classifying one file.</summary>
public sealed record FileClassification(Category Category, CasSubcategory? CasSubcategory, ClassificationHints Hints)
{
    public static readonly FileClassification Unknown = new(Category.Unknown, null, ClassificationHints.None);
    public static readonly FileClassification Corrupt = new(Category.Corrupt, null, ClassificationHints.None);

    public static FileClassification Of(Category category) => new(category, null, ClassificationHints.None);
}
