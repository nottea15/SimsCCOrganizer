using SimsModManager.App.ViewModels;
using SimsModManager.Core.Classification;
using static SimsModManager.App.Tests.TestItems;

namespace SimsModManager.App.Tests;

public sealed class LibraryQueryTests
{
    private static readonly DateTime Never = DateTime.MaxValue;

    [Theory]
    [InlineData("simsTrouble_WavyBob_Hair_AllAges.package", "simsTrouble", "Wavy Bob Hair All Ages")]
    [InlineData("[Peacemaker] Long-Bob.package", "Peacemaker", "Long Bob")]
    [InlineData("hair_long_wavy.package", null, "hair long wavy")]
    [InlineData("Resource.cfg", null, "Resource")]
    [InlineData("simsTrouble_.package", "simsTrouble", "simsTrouble_.package")] // nothing left: keep the file name
    public void ReadableName(string fileName, string? creator, string expected)
    {
        var guess = creator is null ? null : new Core.Creators.CreatorMatch(creator, 0.6, [new(Core.Creators.CreatorSignal.FileNamePrefix, creator + "_")]);
        Assert.Equal(expected, LibraryItem.ReadableName(fileName, guess));
    }

    [Fact]
    public void Item_SplitsFolderAndFileName()
    {
        var nested = Item(@"CAS\Hair\simsTrouble_Bob.package");
        var top = Item("sofa.package");

        Assert.Equal(@"CAS\Hair", nested.Folder);
        Assert.Equal("simsTrouble_Bob.package", nested.FileName);
        Assert.Equal(Path.Combine(Mods, @"CAS\Hair\simsTrouble_Bob.package"), nested.FullPath);
        Assert.Equal("", top.Folder);
    }

    [Theory]
    [InlineData("simsTrouble", "ST")]
    [InlineData("pixelpeach", "PI")]
    [InlineData("Velvet CC", "VC")]
    [InlineData("_", "?")]
    public void Initials(string name, string expected) => Assert.Equal(expected, Labels.Initials(name));

    [Theory]
    [InlineData(0x034AEECBu, "CAS part")]
    [InlineData(0xB61DE6B4u, "Object tuning")]
    [InlineData(0x545AC67Au, "SimData")]
    public void ResourceTypeName_ReadsLikeASentence(uint type, string expected) =>
        Assert.Equal(expected, Labels.ResourceTypeName(type));

    [Fact]
    public void AvatarColor_IsStablePerCreator() =>
        Assert.Equal(Labels.AvatarColor("SIMSTROUBLE"), Labels.AvatarColor("SIMSTROUBLE"));

    [Fact]
    public void Search_MatchesEveryWord_InNamePathOrCreator_IgnoringCase()
    {
        var items = Sample();

        Assert.Equal(2, LibraryQuery.Filter(items, LibraryScope.All, "simstrouble hair", Never).Count);
        Assert.Single(LibraryQuery.Filter(items, LibraryScope.All, "wavy  BOB", Never));
        Assert.Single(LibraryQuery.Filter(items, LibraryScope.All, @"BB\", Never)); // the folder is searchable too
        Assert.Empty(LibraryQuery.Filter(items, LibraryScope.All, "hair sofa", Never));
        Assert.Equal(items.Count, LibraryQuery.Filter(items, LibraryScope.All, "   ", Never).Count);
    }

    [Fact]
    public void Scopes_PickTheirItems()
    {
        var items = Sample();
        int Count(LibraryScope scope) => LibraryQuery.Filter(items, scope, "", FirstScan.AddMinutes(1)).Count;

        Assert.Equal(3, Count(LibraryScope.ForCategory(Category.CreateASim)));
        Assert.Equal(2, Count(LibraryScope.ForSubcategory(CasSubcategory.Hair)));
        Assert.Equal(3, Count(LibraryScope.ForCreator("simsTrouble", "SIMSTROUBLE")));
        Assert.Equal(2, Count(LibraryScope.UnknownCreator)); // the script ("mc" is too short) and "deep"
        Assert.Equal(1, Count(LibraryScope.Problems));
        Assert.Equal(1, Count(LibraryScope.Duplicates));
        Assert.Equal(1, Count(LibraryScope.RecentlyAdded)); // the braids, seen after the first scan
    }

    [Fact]
    public void RecentSince_ExcludesTheFirstScan_AndOldScans()
    {
        var items = Sample();

        Assert.Equal(FirstScan.AddMinutes(1), LibraryQuery.RecentSince(items, FirstScan.AddDays(5)));
        Assert.Equal(FirstScan.AddDays(60) - LibraryQuery.RecentWindow, LibraryQuery.RecentSince(items, FirstScan.AddDays(60)));
        Assert.Equal(DateTime.MaxValue, LibraryQuery.RecentSince([], FirstScan));
    }

    [Fact]
    public void GroupByCreator_BiggestFirst_UnknownLast()
    {
        var groups = LibraryQuery.Group(Sample(), GroupBy.Creator, SortOrder.Name);

        Assert.Equal(["simsTrouble", "PixelPeach", "Unknown creator"], groups.Select(g => g.Title));
        Assert.Equal(["Braids Hair", "Crop Top", "Wavy Bob Hair"], groups[0].Items.Select(i => i.DisplayName));
    }

    [Fact]
    public void GroupByCategory_FollowsTheSidebarOrder_WithCasSubcategories()
    {
        var groups = LibraryQuery.Group(Sample(), GroupBy.Category, SortOrder.Name);

        Assert.Equal(
            ["Create-a-Sim › Hair", "Create-a-Sim › Tops", "Build/Buy", "Script mods", "Gameplay / Tuning"],
            groups.Select(g => g.Title));
    }

    [Fact]
    public void GroupByFolder_ModsRootFirst_ThenAlphabetical()
    {
        var groups = LibraryQuery.Group(Sample(), GroupBy.Folder, SortOrder.Name);

        Assert.Equal(["Mods", @"Mods\a\b\c\d\e\f", @"Mods\BB", @"Mods\CAS"], groups.Select(g => g.Title));
    }

    [Theory]
    [InlineData(SortOrder.Size, new[] { "Wavy Bob Hair", "Braids Hair", "Crop Top" })]
    [InlineData(SortOrder.DateAdded, new[] { "Braids Hair", "Wavy Bob Hair", "Crop Top" })]
    [InlineData(SortOrder.Name, new[] { "Braids Hair", "Crop Top", "Wavy Bob Hair" })]
    public void Sorts(SortOrder sort, string[] expected)
    {
        var simsTrouble = Sample().Take(3);

        var sorted = LibraryQuery.Sort(simsTrouble, sort);

        // Date added ties (same scan) fall back to the earliest id, so the order is stable.
        Assert.Equal(expected, sorted.Select(i => i.DisplayName));
    }

    [Fact]
    public void CreatorName_UsesTheMostCommonSpelling()
    {
        var items = new[] { Item("simsTrouble_A.package"), Item("simsTrouble_B.package"), Item("SIMSTROUBLE_C.package") };

        Assert.Equal("simsTrouble", LibraryQuery.CreatorName(items));
    }
}
