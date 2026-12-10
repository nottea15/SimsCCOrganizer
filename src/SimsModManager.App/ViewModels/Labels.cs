using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>The words the UI uses for categories, problems, resource types and creators. Pure functions.</summary>
public static partial class Labels
{
    /// <summary>Sidebar order: the categories people browse most come first.</summary>
    public static IReadOnlyList<Category> CategoryOrder { get; } =
    [
        Category.CreateASim, Category.BuildBuy, Category.ScriptMod, Category.Tuning, Category.PoseAnimation,
        Category.TrayItem, Category.Archive, Category.Config, Category.Unknown, Category.Junk, Category.Corrupt,
    ];

    public static string CategoryName(Category category) => category switch
    {
        Category.CreateASim => "Create-a-Sim",
        Category.BuildBuy => "Build/Buy",
        Category.ScriptMod => "Script mods",
        Category.Tuning => "Gameplay / Tuning",
        Category.PoseAnimation => "Poses & animations",
        Category.TrayItem => "Tray files",
        Category.Archive => "Archives",
        Category.Config => "Config files",
        Category.Junk => "Other files",
        Category.Corrupt => "Damaged files",
        _ => "Unknown",
    };

    public static string SubcategoryName(CasSubcategory subcategory) => subcategory switch
    {
        CasSubcategory.Hair => "Hair",
        CasSubcategory.Hat => "Hats",
        CasSubcategory.Top => "Tops",
        CasSubcategory.Bottom => "Bottoms",
        CasSubcategory.FullBody => "Full body",
        CasSubcategory.Shoes => "Shoes",
        CasSubcategory.Accessory => "Accessories",
        CasSubcategory.FacialHair => "Facial hair",
        CasSubcategory.Makeup => "Makeup",
        CasSubcategory.Eyebrows => "Eyebrows",
        CasSubcategory.Eyes => "Eyes",
        CasSubcategory.SkinDetail => "Skin details",
        CasSubcategory.Tattoo => "Tattoos",
        _ => "Other CAS",
    };

    /// <summary>The short tag on a card: the CAS subcategory, or a one-word category.</summary>
    public static string TagName(FileClassification classification) => classification switch
    {
        { Category: Category.CreateASim, CasSubcategory: { } sub } => SubcategoryName(sub),
        { Category: Category.CreateASim } => "CAS",
        { Category: Category.ScriptMod } => "Script mod",
        { Category: Category.Tuning } => "Tuning",
        { Category: Category.PoseAnimation } => "Pose",
        { Category: Category.TrayItem } => "Tray",
        { Category: Category.Archive } => "Archive",
        { Category: Category.Config } => "Config",
        { Category: Category.Junk } => "Other",
        { Category: Category.Corrupt } => "Damaged",
        { Category: var category } => CategoryName(category),
    };

    /// <summary>One sentence per problem, saying why it matters.</summary>
    public static IReadOnlyList<string> ProblemTexts(FileProblems problems)
    {
        var list = new List<string>();
        void Add(FileProblems flag, string text)
        {
            if ((problems & flag) != 0)
            {
                list.Add(text);
            }
        }

        Add(FileProblems.ScriptTooDeep, "This script mod is more than one folder deep inside Mods, so the game won't load it.");
        Add(FileProblems.PackageTooDeep, "This package is in more nested folders than Resource.cfg allows, so the game won't load it.");
        Add(FileProblems.TrayFileInMods, "Tray files (saved Sims, lots and rooms) belong in the Tray folder, not in Mods.");
        Add(FileProblems.UnextractedArchive, "This is a zipped download: it has to be extracted before the game can use it.");
        Add(FileProblems.Corrupt, "The file is damaged and can't be read.");
        Add(FileProblems.EmptyFile, "The file is empty.");
        Add(FileProblems.Unreadable, "The file couldn't be opened (another program may be using it). Scan again later.");
        return list;
    }

    /// <summary>Friendly names for the resource types people recognize; the library's own name for the rest.</summary>
    public static string ResourceTypeName(uint type) => type switch
    {
        ResourceTypes.CasPart => "CAS part",
        ResourceTypes.CasPartThumbnail or ResourceTypes.BuyBuildThumbnail or ResourceTypes.BodyPartThumbnail => "Thumbnail",
        ResourceTypes.ObjectDefinition => "Object definition",
        ResourceTypes.ObjectCatalog => "Catalog entry",
        ResourceTypes.StringTable => "String table",
        ResourceTypes.Clip => "Animation clip",
        ResourceTypes.SimData => "SimData",
        ResourceTypes.CombinedTuning => "Combined tuning",
        _ => Sentence(ResourceTypes.NameOf(type)),
    };

    // "ObjectTuning" → "Object tuning": the code name, read like the other rows. Hex fallbacks pass through.
    private static string Sentence(string codeName) =>
        WordStart().Replace(codeName, m => " " + m.Value.ToLowerInvariant());

    [GeneratedRegex("(?<=[a-z])[A-Z](?=[a-z])")]
    private static partial Regex WordStart();

    public static string Hex(uint type) => "0x" + type.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>"simsTrouble" → "ST", "pixelpeach" → "PI": a capital inside the name marks the second initial.</summary>
    public static string Initials(string name)
    {
        var letters = name.Where(char.IsLetterOrDigit).ToArray();
        if (letters.Length == 0)
        {
            return "?";
        }

        var second = letters.Skip(1).FirstOrDefault(char.IsUpper);
        var initials = second != default ? $"{letters[0]}{second}" : new string(letters.Take(2).ToArray());
        return initials.ToUpperInvariant();
    }

    private static readonly Color[] AvatarColors =
    [
        Color.Parse("#F06BA8"), Color.Parse("#F59E0B"), Color.Parse("#8B5CF6"), Color.Parse("#4C8DF6"),
        Color.Parse("#14B8C4"), Color.Parse("#16B47E"), Color.Parse("#E4572E"), Color.Parse("#64748B"),
    ];

    /// <summary>"file name + patreon.com/simstrouble": the clues behind a creator, for "Detected from: …".</summary>
    public static string EvidenceList(CreatorMatch match) =>
        string.Join(" + ", match.Evidence.Select(EvidenceName).Distinct());

    public static string EvidenceName(CreatorEvidence evidence) => evidence.Signal switch
    {
        CreatorSignal.UserRule => $"your rule ({evidence.Detail})",
        CreatorSignal.Assigned => "set by you",
        CreatorSignal.SourceUrl => evidence.Detail,
        CreatorSignal.BracketTag or CreatorSignal.FileNamePrefix or CreatorSignal.ByLine or CreatorSignal.GluedName => "file name",
        CreatorSignal.KnownCreator => "a confirmed creator",
        CreatorSignal.SharedName => $"{evidence.Detail} share the name",
        CreatorSignal.Folder => $"folder “{evidence.Detail}”",
        CreatorSignal.ArchiveName => $"zip “{evidence.Detail}”",
        CreatorSignal.SameArchive => "other files from the same zip",
        _ => evidence.Detail,
    };

    /// <summary>Short chip names for download sites, as the mockup writes them ("TSR", "Curse").</summary>
    public static string SiteName(string site) => site switch
    {
        DownloadSites.TheSimsResource => "TSR",
        DownloadSites.CurseForge => "Curse",
        _ => site,
    };

    /// <summary>The chip's color square (mockup .src-patreon, .src-tsr, …); grey for other sites and folders.</summary>
    public static Color SiteColor(string site) => site switch
    {
        DownloadSites.Patreon => Color.Parse("#FF5A4E"),
        DownloadSites.TheSimsResource => Color.Parse("#3A9BDC"),
        DownloadSites.Tumblr => Color.Parse("#36465D"),
        DownloadSites.CurseForge => Color.Parse("#F16436"),
        _ => Color.Parse("#A0A7B6"),
    };

    /// <summary>Below this a confidence pill is amber (the review screen's "Confirm all ≥ 85%").</summary>
    public const int HighConfidencePercent = 85;

    /// <summary>A stable color per creator. FNV-1a, because string.GetHashCode changes on every run.</summary>
    public static Color AvatarColor(string key)
    {
        var hash = 2166136261u;
        foreach (var c in key)
        {
            hash = unchecked((hash ^ c) * 16777619);
        }

        return AvatarColors[hash % (uint)AvatarColors.Length];
    }

    public static Color UnknownCreatorColor { get; } = Color.Parse("#F5A524");
}
