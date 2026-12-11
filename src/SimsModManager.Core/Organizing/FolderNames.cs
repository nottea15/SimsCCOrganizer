using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// Folder names for categories and subcategories (mockup frame 02: "Create-a-Sim", "Build-Buy"). These are names on
/// disk, so they avoid characters a folder can't have ("Build/Buy" is the UI's label, "Build-Buy" the folder) and
/// stay stable: renaming one would move every organized file on the next run.
/// </summary>
public static class FolderNames
{
    /// <summary>Where files without a confident creator go, when the user keeps that rule on.</summary>
    public const string UnknownCreator = "_Unknown Creator";

    public static string Of(Category category) => category switch
    {
        Category.CreateASim => "Create-a-Sim",
        Category.BuildBuy => "Build-Buy",
        Category.ScriptMod => "Script Mods",
        Category.Tuning => "Gameplay & Tuning",
        Category.PoseAnimation => "Poses & Animations",
        Category.TrayItem => "Tray Files",
        Category.Archive => "Archives",
        Category.Config => "Config",
        Category.Corrupt => "Damaged",
        _ => "Other", // Unknown, Junk
    };

    /// <summary>
    /// Short category names for prefixes (the <c>{Cat}</c> token: <c>CAS_Hair</c>, <c>BB</c>). On-disk names like
    /// <see cref="Of(Category)"/>, so they stay stable for the same reason.
    /// </summary>
    public static string ShortOf(Category category) => category switch
    {
        Category.CreateASim => "CAS",
        Category.BuildBuy => "BB",
        Category.ScriptMod => "Script",
        Category.Tuning => "Tuning",
        Category.PoseAnimation => "Poses",
        Category.TrayItem => "Tray Files",
        Category.Archive => "Archives",
        Category.Config => "Config",
        Category.Corrupt => "Damaged",
        _ => "Other",
    };

    public static string Of(CasSubcategory subcategory) => subcategory switch
    {
        CasSubcategory.Hair => "Hair",
        CasSubcategory.Hat => "Hats",
        CasSubcategory.Top => "Tops",
        CasSubcategory.Bottom => "Bottoms",
        CasSubcategory.FullBody => "Full Body",
        CasSubcategory.Shoes => "Shoes",
        CasSubcategory.Accessory => "Accessories",
        CasSubcategory.FacialHair => "Facial Hair",
        CasSubcategory.Makeup => "Makeup",
        CasSubcategory.Eyebrows => "Eyebrows",
        CasSubcategory.Eyes => "Eyes",
        CasSubcategory.SkinDetail => "Skin Details",
        CasSubcategory.Tattoo => "Tattoos",
        _ => "Other",
    };
}
