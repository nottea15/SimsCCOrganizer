using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Data;
using SimsModManager.Core.Duplicates;
using SimsModManager.Core.Files;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Tests.Duplicates;

public sealed class DuplicateRankingTests
{
    private static long _nextId;

    internal static IndexedFile Indexed(
        string path, DateTime? written = null, bool disabled = false, Category category = Category.CreateASim,
        FileProblems problems = FileProblems.None, string hash = "h1", long size = 100) =>
        new(Interlocked.Increment(ref _nextId), path, size, written ?? new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc),
            FileKind.Package, path.Count(c => c == '\\'), hash, new FileClassification(category, null, ClassificationHints.None),
            problems, null, null, new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc), disabled);

    [Theory]
    [InlineData(@"Mods\hair (2).package", true)]
    [InlineData(@"hair(1).package", true)]
    [InlineData(@"hair - Copy.package", true)]
    [InlineData(@"hair - Copy (3).package", true)]
    [InlineData(@"hair copy.package", true)]
    [InlineData(@"hair_copy.package", true)]
    [InlineData(@"hair.package", false)]
    [InlineData(@"hair_v2.package", false)]
    [InlineData(@"hair (2) braids.package", false)]
    [InlineData(@"copycat_hair.package", false)]
    public void CopyNames_AreRecognised_VersionNumbersAreNot(string path, bool isCopy) =>
        Assert.Equal(isCopy, DuplicateRanking.IsCopyName(path));

    [Fact]
    public void OriginalName_KeepsTheFileNotNamedLikeACopy_EvenIfItIsOlder()
    {
        var copy = Indexed(@"Build-Buy\Pierisim\pantry (2).package", written: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var original = Indexed(@"Build-Buy\Pierisim\pantry.package");

        Assert.Same(original, DuplicateRanking.Pick([copy, original], KeepRule.OriginalName));
    }

    [Fact]
    public void OriginalName_PrefersEnabled_ThenTheOrganizedFolder()
    {
        var dump = Indexed(@"Downloads dump\WavyBob.package");
        var organized = Indexed(@"Create-a-Sim\simsTrouble\WavyBob.package");
        var disabled = Indexed(@"Create-a-Sim\simsTrouble\WavyBob.package", disabled: true);

        Assert.Same(organized, DuplicateRanking.Pick([disabled, dump, organized], KeepRule.OriginalName));
        Assert.Same(dump, DuplicateRanking.Pick([disabled, dump], KeepRule.OriginalName));
    }

    [Fact]
    public void OrganizedFolder_WinsOverAnOriginalNameElsewhere()
    {
        var loose = Indexed("WavyBob.package");
        var organized = Indexed(@"Create-a-Sim\simsTrouble\WavyBob (1).package");

        Assert.Same(organized, DuplicateRanking.Pick([loose, organized], KeepRule.OrganizedFolder));
        Assert.Same(loose, DuplicateRanking.Pick([loose, organized], KeepRule.OriginalName));
    }

    [Fact]
    public void OrganizedFolder_FollowsARenamedCategory()
    {
        var names = CategoryCatalog.Default.With(new(new(Category.CreateASim), "CAS"));
        var loose = Indexed("WavyBob.package");
        var organized = Indexed(@"CAS\simsTrouble\WavyBob (1).package");
        var oldFolder = Indexed(@"Create-a-Sim\simsTrouble\WavyBob (2).package");

        Assert.True(DuplicateRanking.IsOrganized(organized, names));
        Assert.False(DuplicateRanking.IsOrganized(oldFolder, names)); // the next organize moves it to CAS
        Assert.Same(organized, DuplicateRanking.Pick([loose, oldFolder, organized], KeepRule.OrganizedFolder, names: names));
    }

    [Fact]
    public void OrganizedFolder_IsTheCategorysOwnFolder_OrTheChosenCategorys()
    {
        var holiday = CategoryKey.Custom(1);
        var names = new CategoryCatalog([new(new(Category.CreateASim), null, Folder: "CC Hair"), new(holiday, "Holiday")]);
        var inOwn = Indexed(@"CC Hair\simsTrouble\WavyBob.package");
        var assigned = Indexed(@"Holiday\WavyBob (1).package");
        var loose = Indexed("WavyBob (2).package");

        Assert.True(DuplicateRanking.IsOrganized(inOwn, names));
        Assert.False(DuplicateRanking.IsOrganized(assigned, names)); // detected Create-a-Sim: Holiday isn't its folder
        Assert.True(DuplicateRanking.IsOrganized(assigned, names, holiday));
        Assert.False(DuplicateRanking.IsOrganized(inOwn, names, holiday)); // put in Holiday: CC Hair isn't its folder any more
        Assert.Same(assigned, DuplicateRanking.Pick([loose, assigned], KeepRule.OrganizedFolder, names: names,
            assignments: new Dictionary<long, CategoryKey> { [assigned.Id] = holiday }));
    }

    [Fact]
    public void Newest_KeepsTheLatestFileDate()
    {
        var old = Indexed("a.package", written: new DateTime(2026, 6, 14, 0, 0, 0, DateTimeKind.Utc));
        var recent = Indexed(@"x\a (2).package", written: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Same(recent, DuplicateRanking.Pick([old, recent], KeepRule.Newest));
    }

    [Fact]
    public void Ties_AreBrokenByPath_SoThePickIsStable()
    {
        var b = Indexed(@"b\a.package");
        var a = Indexed(@"a\a.package");

        Assert.Same(a, DuplicateRanking.Pick([b, a], KeepRule.OriginalName));
        Assert.Same(a, DuplicateRanking.Pick([a, b], KeepRule.OriginalName));
    }

    [Theory]
    [InlineData(@"Create-a-Sim\simsTrouble\x.package", false, FileProblems.None, true)]
    [InlineData(@"simsTrouble\Create-a-Sim\x.package", false, FileProblems.None, true)] // {Creator}/{Category}
    [InlineData(@"Build-Buy\x.package", false, FileProblems.None, false)]               // the wrong category's folder
    [InlineData(@"Create-a-Sim\x.package", true, FileProblems.None, false)]             // disabled
    [InlineData(@"Create-a-Sim\a\b\c\d\e\x.package", false, FileProblems.PackageTooDeep, false)]
    [InlineData(@"x.package", false, FileProblems.None, false)]
    public void Organized_MeansEnabledLoadedAndInItsCategorysFolder(string path, bool disabled, FileProblems problems, bool organized) =>
        Assert.Equal(organized, DuplicateRanking.IsOrganized(Indexed(path, disabled: disabled, problems: problems)));
    [Theory]
    [InlineData(KeepRule.OriginalName)]
    [InlineData(KeepRule.OrganizedFolder)]
    [InlineData(KeepRule.Newest)]
    public void EveryRule_KeepsTheCopyTheGameLoads(KeepRule rule)
    {
        // The disabled copy has the original name and is newer; the too-deep one is organized. Only the copy named
        // like a copy loads, so it must stay: trashing it would take the item out of the game.
        var disabled = Indexed(@"Create-a-Sim\WavyBob.package", written: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), disabled: true);
        var tooDeep = Indexed(@"Create-a-Sim\a\b\c\d\e\WavyBob.package", written: new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc), problems: FileProblems.PackageTooDeep);
        var loads = Indexed(@"WavyBob (2).package");

        Assert.Same(loads, DuplicateRanking.Pick([disabled, tooDeep, loads], rule));
    }

    [Fact]
    public void APackage_StaysBesideItsKeptScript()
    {
        var newer = Indexed(@"B\mccc.package", written: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var besideScript = Indexed(@"A\mccc.package");
        var keptScript = Indexed(@"A\mccc.ts4script") with { Kind = FileKind.Script };

        Assert.Same(newer, DuplicateRanking.Pick([besideScript, newer], KeepRule.Newest));
        Assert.Same(besideScript, DuplicateRanking.Pick([besideScript, newer], KeepRule.Newest, new HashSet<string> { DuplicateRanking.PairKey(keptScript) }));
    }
    [Fact]
    public void KeepNewest_KeepsTheNewestCopy_EvenWhenItDoesntLoad()
    {
        // The button says "newest", so it keeps the newest: the rule's "loads first" is for automatic picks.
        var older = Indexed(@"Create-a-Sim\WavyBob.package");
        var newerDisabled = Indexed(@"Create-a-Sim\WavyBob_v2.package", written: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), disabled: true);

        Assert.Same(newerDisabled, DuplicateRanking.Newest([older, newerDisabled]));
        Assert.Same(older, DuplicateRanking.Pick([older, newerDisabled], KeepRule.Newest));
    }
}
