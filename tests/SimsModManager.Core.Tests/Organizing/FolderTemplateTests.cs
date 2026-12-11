using SimsModManager.Core.Classification;
using SimsModManager.Core.Organizing;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>Parsing folder patterns and turning a file's category and creator into folder names.</summary>
public sealed class FolderTemplateTests
{
    private static readonly FolderValues Hair = new(Category.CreateASim, CasSubcategory.Hair, "simsTrouble");
    private static readonly FolderValues Sofa = new(Category.BuildBuy, null, "Pierisim");

    [Fact]
    public void BuiltIns_AreTheMockupsThree_ThenTheFlatOne()
    {
        Assert.Equal(
            ["{Category}/{Creator}", "{Creator}/{Category}", "{Category}/{Subcategory}", "{Cat}_{Subcategory}/{Creator}"],
            FolderTemplate.BuiltIn.Select(t => t.Pattern));
        Assert.Equal(
            ["Category / Creator", "Creator / Category", "Category / Subcategory", "Category_Subcategory / Creator"],
            FolderTemplate.BuiltIn.Select(t => t.DisplayName));
    }

    [Fact]
    public void Flat_PutsTheShortCategory_AndTheSubcategory_InOneFolder()
    {
        Assert.Equal(["CAS_Hair", "simsTrouble"], FolderTemplate.FlatCategoryCreator.Render(Hair));
        Assert.Equal(["CAS_Tops", "simsTrouble"], FolderTemplate.FlatCategoryCreator.Render(new FolderValues(Category.CreateASim, CasSubcategory.Top, "simsTrouble")));
    }

    [Fact]
    public void Flat_WithoutASubcategory_DropsTheSeparator() // Build/Buy has none yet: "BB", not "BB_"
    {
        Assert.Equal(["BB", "Pierisim"], FolderTemplate.FlatCategoryCreator.Render(Sofa));
        Assert.Equal(["Script"], FolderTemplate.FlatCategoryCreator.Render(new FolderValues(Category.ScriptMod, null, null)));
    }

    [Fact]
    public void OnlyAJoinerBetweenTwoTokens_GoesWithAnEmptyOne()
    {
        // " - " only joins: it goes. "] " closes the bracket opened before {Cat}: it stays, as do words at the edges.
        Assert.Equal(["Pierisim"], FolderTemplate.Parse("{Creator} - {Subcategory}").Render(Sofa));
        Assert.Equal(["[CAS] Hair only"], FolderTemplate.Parse("[{Cat}] {Subcategory} only").Render(Hair));
        Assert.Equal(["[BB] only"], FolderTemplate.Parse("[{Cat}] {Subcategory} only").Render(Sofa));
    }

    [Fact]
    public void CategoryCreator() => Assert.Equal(["Create-a-Sim", "simsTrouble"], FolderTemplate.CategoryCreator.Render(Hair));

    [Fact]
    public void CreatorCategory() => Assert.Equal(["Pierisim", "Build-Buy"], FolderTemplate.CreatorCategory.Render(Sofa));

    [Fact]
    public void CategorySubcategory()
    {
        Assert.Equal(["Create-a-Sim", "Hair"], FolderTemplate.CategorySubcategory.Render(Hair));
        Assert.Equal(["Build-Buy"], FolderTemplate.CategorySubcategory.Render(Sofa)); // no subcategory: that level is left out
    }

    [Fact]
    public void NoCreator_LeavesThatLevelOut() =>
        Assert.Equal(["Create-a-Sim"], FolderTemplate.CategoryCreator.Render(Hair with { Creator = null }));

    [Fact]
    public void TheUnknownCreatorFolder_IsAnOrdinaryName() =>
        Assert.Equal(["Create-a-Sim", "_Unknown Creator"], FolderTemplate.CategoryCreator.Render(Hair with { Creator = FolderNames.UnknownCreator }));

    [Theory]
    [InlineData("Pixel:Peach?", "Pixel-Peach")]
    [InlineData("CON", "CON_")]
    [InlineData("Velvet CC.", "Velvet CC")]
    public void CreatorNames_AreSanitized(string creator, string folder) =>
        Assert.Equal(["Create-a-Sim", folder], FolderTemplate.CategoryCreator.Render(Hair with { Creator = creator }));

    [Fact]
    public void ACreatorWithNothingUsable_LeavesThatLevelOut() =>
        Assert.Equal(["Create-a-Sim"], FolderTemplate.CategoryCreator.Render(Hair with { Creator = "???" }));

    [Theory]
    [MemberData(nameof(AllCategories))]
    public void EveryCategory_HasASafeFolderName(Category category)
    {
        var name = FolderNames.Of(category);

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(name, FolderNameSanitizer.Sanitize(name));
    }

    [Theory]
    [MemberData(nameof(AllCategories))]
    public void EveryCategory_HasASafeShortName(Category category)
    {
        var name = FolderNames.ShortOf(category);

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(name, FolderNameSanitizer.Sanitize(name));
    }

    [Theory]
    [MemberData(nameof(AllSubcategories))]
    public void EverySubcategory_HasASafeFolderName(CasSubcategory subcategory)
    {
        var name = FolderNames.Of(subcategory);

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(name, FolderNameSanitizer.Sanitize(name));
    }

    [Theory]
    [InlineData("{Category}/{Creator}")]
    [InlineData("Mods/{Category}/{Creator}/")]    // as the mockup writes it
    [InlineData(@"Mods\{Category}\{Creator}\")]
    [InlineData("{category}/{CREATOR}")]          // token names ignore case
    [InlineData(" {Category} / {Creator} ")]
    public void Parse_Normalizes(string pattern)
    {
        var template = FolderTemplate.Parse(pattern);

        Assert.Equal("{Category}/{Creator}", template.Pattern);
        Assert.Equal(FolderTemplate.CategoryCreator, template);
        Assert.Equal(FolderTemplate.CategoryCreator.GetHashCode(), template.GetHashCode());
    }

    [Fact]
    public void Literals_AndTokens_CanMix()
    {
        var template = FolderTemplate.Parse("CC/{Creator} Stuff/{Category}");

        Assert.Equal(["CC", "simsTrouble Stuff", "Create-a-Sim"], template.Render(Hair));
        Assert.Equal(["CC", "Stuff", "Create-a-Sim"], template.Render(Hair with { Creator = null })); // the words remain
        Assert.Equal("CC / Creator Stuff / Category", template.DisplayName);
    }

    [Fact]
    public void AnEmptyPattern_PutsEverythingInMods()
    {
        Assert.True(FolderTemplate.TryParse("Mods/", out var template, out _));
        Assert.Empty(template.Render(Hair));
    }

    [Theory]
    [InlineData("{Colour}/{Creator}", "“{Colour}” isn't a folder token. Use {Category}, {Cat} (short: CAS, BB…), {Subcategory} or {Creator}.")]
    [InlineData("{Category/{Creator}", "A “{” has no closing “}”.")]
    [InlineData("Category}/{Creator}", "A “}” has no opening “{”.")]
    [InlineData("{Category}{Creator}", "Put something between {Category} and {Creator}, or each in its own folder.")]
    [InlineData(@"C:\{Creator}", "The pattern is a folder inside Mods, not a full path.")]
    [InlineData(@"\\server\{Creator}", "The pattern is a folder inside Mods, not a full path.")]
    [InlineData("/{Creator}", "The pattern is a folder inside Mods, not a full path.")]
    [InlineData("../{Creator}", "“..” would leave the Mods folder.")]
    [InlineData("./{Creator}", "“.” isn't a folder name.")]
    [InlineData("{Category}//{Creator}", "A folder name is empty.")]
    [InlineData("What?/{Creator}", "“?” can't be in a folder name.")]
    [InlineData("CON/{Creator}", "“CON” is reserved by Windows.")]
    [InlineData("Tray/{Creator}", "Tray files have their own folder; the pattern is for Mods.")]
    [InlineData("a/b/c/d/e/{Creator}", "At most 5 folders deep: the game ignores packages deeper than that.")]
    public void Parse_ExplainsWhatIsWrong(string pattern, string error)
    {
        Assert.False(FolderTemplate.TryParse(pattern, out var template, out var message));
        Assert.Null(template);
        Assert.Equal(error, message);
        Assert.Throws<FormatException>(() => FolderTemplate.Parse(pattern));
    }

    [Fact]
    public void Tokens_ListsWhatThePatternUses()
    {
        Assert.Equal([FolderToken.Category, FolderToken.Creator], FolderTemplate.CategoryCreator.Tokens);
        Assert.Equal([FolderToken.Category, FolderToken.Subcategory], FolderTemplate.CategorySubcategory.Tokens);
    }

    public static TheoryData<Category> AllCategories() => [.. Enum.GetValues<Category>()];

    public static TheoryData<CasSubcategory> AllSubcategories() => [.. Enum.GetValues<CasSubcategory>()];
}
