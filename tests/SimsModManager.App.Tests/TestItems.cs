using SimsModManager.App.ViewModels;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.Tests;

/// <summary>Library items without a database, for ViewModel tests that only need the in-memory logic.</summary>
internal static class TestItems
{
    public const string Mods = @"C:\Sandbox\The Sims 4\Mods";

    private static long _nextId;

    public static readonly DateTime FirstScan = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

    public static LibraryItem Item(
        string relativePath,
        Category category = Category.CreateASim,
        CasSubcategory? subcategory = null,
        long size = 1000,
        DateTime? firstSeen = null,
        DateTime? modified = null,
        FileProblems problems = FileProblems.None,
        bool duplicate = false,
        string mods = Mods,
        string? contentHash = null,
        bool disabled = false,
        ZoneInfo? zone = null)
    {
        var kind = relativePath.EndsWith(".ts4script", StringComparison.OrdinalIgnoreCase) ? FileKind.Script : FileKind.Package;
        CasSubcategory? sub = category == Category.CreateASim ? subcategory ?? CasSubcategory.Hair : null;
        var file = new IndexedFile(
            Interlocked.Increment(ref _nextId), relativePath, size, modified ?? FirstScan, kind, relativePath.Count(c => c == '\\'),
            contentHash, new FileClassification(category, sub, ClassificationHints.None), problems, Error: null, CreatorId: null,
            firstSeen ?? FirstScan, disabled, zone);
        return new LibraryItem(file, GamePaths.FromUserSelection(mods), duplicate, CreatorDetector.Detect([new CreatorInput(relativePath)])[0]);
    }

    /// <summary>
    /// Six items: simsTrouble hair ×2 and top, PixelPeach sofa (a duplicate), an unknown-creator script, and a
    /// too-deep package with a problem.
    /// </summary>
    public static IReadOnlyList<LibraryItem> Sample() =>
    [
        Item(@"CAS\simsTrouble_WavyBob_Hair.package", subcategory: CasSubcategory.Hair, size: 4000),
        Item(@"CAS\simsTrouble_Braids_Hair.package", subcategory: CasSubcategory.Hair, size: 2000, firstSeen: FirstScan.AddDays(3)),
        Item(@"CAS\simsTrouble_Crop_Top.package", subcategory: CasSubcategory.Top, size: 1000),
        Item(@"BB\PixelPeach_Sofa.package", Category.BuildBuy, size: 9000, duplicate: true),
        Item("mc_cmd_center.ts4script", Category.ScriptMod, size: 500),
        Item(@"a\b\c\d\e\f\deep.package", Category.Tuning, size: 100, problems: FileProblems.PackageTooDeep),
    ];
}
