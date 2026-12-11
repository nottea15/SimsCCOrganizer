using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Organizing;

namespace SimsModManager.Core.Tests.Categories;

public sealed class CategoryCatalogTests
{
    private static readonly CategoryKey Cas = new(Category.CreateASim);
    private static readonly CategoryKey Hair = new(Category.CreateASim, CasSubcategory.Hair);

    [Fact]
    public void WithoutRenames_TheFoldersAreTheBuiltInOnes()
    {
        var catalog = CategoryCatalog.Default;

        Assert.All(Enum.GetValues<Category>(), c => Assert.Equal(FolderNames.Of(c), catalog.FolderOf(c)));
        Assert.All(Enum.GetValues<Category>(), c => Assert.Equal(FolderNames.ShortOf(c), catalog.ShortFolderOf(c)));
        Assert.All(Enum.GetValues<CasSubcategory>(), s => Assert.Equal(FolderNames.Of(s), catalog.FolderOf(s)));
        Assert.True(catalog.IsEmpty);
        Assert.True(catalog.IsValid);
    }

    [Fact]
    public void ARename_IsTheLabelAndTheFolder_MadeFolderSafe()
    {
        var catalog = new CategoryCatalog([new(Cas, "  CAS  ", "C"), new(new(Category.BuildBuy), "Build/Buy"), new(Hair, "Hairstyles")]);

        Assert.Equal("CAS", catalog.NameOf(Cas));
        Assert.Equal("CAS", catalog.FolderOf(Category.CreateASim));
        Assert.Equal("C", catalog.ShortFolderOf(Category.CreateASim));
        Assert.Equal("Build/Buy", catalog.NameOf(new(Category.BuildBuy))); // the label as typed
        Assert.Equal("Build-Buy", catalog.FolderOf(Category.BuildBuy));    // the folder can't have a "/"
        Assert.Equal("Hairstyles", catalog.FolderOf(CasSubcategory.Hair));
        Assert.Equal("Tops", catalog.FolderOf(CasSubcategory.Top));        // the rest stay
        Assert.True(catalog.IsValid);
    }

    [Fact]
    public void BlankNames_Reset_AndOnlyCategoriesThatOrganizeSortsCanBeRenamed()
    {
        var catalog = new CategoryCatalog(
        [
            new(Cas, "CAS"),
            new(Cas, " ", null),                                    // the last one wins: a reset
            new(new(Category.TrayItem), "Saved Sims"),               // never gets a category folder
            new(Hair, "Hair", "H"),                                  // a subcategory has no short name
        ]);

        Assert.Null(catalog.NameOf(Cas));
        Assert.Null(catalog.NameOf(new(Category.TrayItem)));
        Assert.Equal([new CategoryName(Hair, "Hair")], catalog.Names);
        Assert.Equal("Create-a-Sim", catalog.With(new(Cas, "CAS")).With(new(Cas, null)).FolderOf(Category.CreateASim));
    }

    [Theory]
    [InlineData("???", "A name needs at least one letter or digit.")]
    [InlineData("tray", "“Tray” is the game's own folder for saved Sims and lots.")]
    [InlineData("build-buy", "Another category already uses the folder name “build-buy”.")] // the built-in name, any case
    [InlineData("Build/Buy", "Another category already uses the folder name “Build-Buy”.")] // the same once folder-safe
    public void ACategoryName_ThatCantBeAFolder_OrIsTaken_IsAProblem(string name, string problem)
    {
        var catalog = CategoryCatalog.Default.With(new(Cas, name));

        Assert.Equal(problem, catalog.NameProblem(Cas));
        Assert.False(catalog.IsValid);
    }

    [Theory]
    [InlineData(Category.CreateASim)]
    [InlineData(Category.Tuning)]
    [InlineData(Category.PoseAnimation)]
    public void TakingTheOtherFolder_IsAProblemToo(Category category)
    {
        // "Other" is Unknown's folder, and Unknown is the enum's first value: a clash with it must still count.
        var key = new CategoryKey(category);
        var catalog = CategoryCatalog.Default.With(new(key, "other"));

        Assert.Equal("Another category already uses the folder name “other”.", catalog.NameProblem(key));
        Assert.False(catalog.IsValid);
    }

    [Fact]
    public void TheFlatTemplate_NeverRendersTwoCategoriesIntoOneFolder()
    {
        // {Cat}_{Subcategory}: Build/Buy's short name "CAS_Hair" would share Mods\CAS_Hair with Create-a-Sim's hair.
        var shortName = CategoryCatalog.Default.With(new(new(Category.BuildBuy), null, "cas_hair"));
        Assert.Equal("Another category already uses the short name “cas_hair”.", shortName.ShortNameProblem(Category.BuildBuy));

        // {Category}_{Subcategory} with full names, and from the other side: Create-a-Sim renamed onto the clash.
        var name = CategoryCatalog.Default.With(new(new(Category.Tuning), "Sims_Tops")).With(new(Cas, "Sims"));
        Assert.Equal("Another category already uses the folder name “Sims_Tops”.", name.NameProblem(new(Category.Tuning)));
        Assert.False(name.IsValid);
    }

    [Fact]
    public void SubcategoryNames_AreUniqueWithinTheirCategoryOnly()
    {
        Assert.Equal("Another subcategory already uses the folder name “tops”.", CategoryCatalog.Default.With(new(Hair, "tops")).NameProblem(Hair));
        Assert.Null(CategoryCatalog.Default.With(new(Hair, "Build-Buy")).NameProblem(Hair)); // a category's name: another level
        var swapped = CategoryCatalog.Default.With(new(Hair, "Tops")).With(new(new(Category.CreateASim, CasSubcategory.Top), "Hair"));
        Assert.True(swapped.IsValid); // swapping two names is fine
    }

    [Fact]
    public void ShortNames_AreUnique_SoTheFlatTemplateNeverSharesAFolder()
    {
        var catalog = CategoryCatalog.Default.With(new(Cas, null, "bb"));

        Assert.Equal("Another category already uses the short name “bb”.", catalog.ShortNameProblem(Category.CreateASim));
        Assert.Null(CategoryCatalog.Default.With(new(Cas, null, "Sims")).ShortNameProblem(Category.CreateASim));
        Assert.Equal("“Tray” is the game's own folder for saved Sims and lots.", CategoryCatalog.Default.With(new(Cas, null, "TRAY")).ShortNameProblem(Category.CreateASim));
    }

    [Theory]
    [InlineData("CreateASim")]
    [InlineData("CreateASim/Hair")]
    [InlineData("Unknown")]
    public void Keys_RoundTripThroughTheirCode(string code)
    {
        Assert.True(CategoryKey.TryParse(code, out var key));
        Assert.Equal(code, key.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Furniture")]
    [InlineData("CreateASim/Wings")]
    [InlineData("createasim")]
    [InlineData("42")]
    public void UnknownCodes_DontParse(string? code) => Assert.False(CategoryKey.TryParse(code, out _));
}
