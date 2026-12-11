using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Tests.Categories;

/// <summary>The user's own categories and subcategories (Feature D) in the catalog.</summary>
public sealed class CustomCategoryTests
{
    private static readonly CategoryKey Cas = new(Category.CreateASim);
    private static readonly CategoryKey BuildBuy = new(Category.BuildBuy);
    private static readonly CategoryKey LongHair = CategoryKey.Custom(1);
    private static readonly CategoryKey Kitchen = CategoryKey.Custom(2);
    private static readonly CategoryKey Holiday = CategoryKey.Custom(3);
    private static readonly CategoryKey Xmas = CategoryKey.Custom(4);

    private static readonly CategoryCatalog Catalog = new(
    [
        new(LongHair, "Long hair", Parent: Cas),
        new(Kitchen, "Kitchen", Parent: BuildBuy, Folder: "Kitchen stuff"),
        new(Holiday, "Holiday", "Hol", Color: CategoryColors.Amber),
        new(Xmas, "Christmas", Parent: Holiday),
    ]);

    [Fact]
    public void OwnCategories_SitWithTheBuiltInOnes_InTheScreensOrder()
    {
        var keys = Catalog.Keys.ToList();

        Assert.Equal(new CategoryKey(Category.CreateASim, CasSubcategory.Other), keys[keys.IndexOf(LongHair) - 1]); // after CAS's own
        Assert.Equal(keys.IndexOf(BuildBuy) + 1, keys.IndexOf(Kitchen));
        Assert.Equal([Holiday, Xmas], keys.TakeLast(2));
        Assert.Equal(Cas, Catalog.ParentOf(LongHair));
        Assert.Null(Catalog.ParentOf(Holiday));
        Assert.Equal([Xmas], Catalog.ChildrenOf(Holiday));
        Assert.True(Catalog.IsValid);
    }

    [Fact]
    public void FolderValues_UseTheCategoryAndTheSubcategory()
    {
        Assert.Equal(new("Build-Buy", "BB", "Kitchen", "Pierisim"), Catalog.ValuesFor(Kitchen, "Pierisim"));
        Assert.Equal(new("Holiday", "Hol", "Christmas", null), Catalog.ValuesFor(Xmas, null));
        Assert.Equal(new("Holiday", "Hol", null, null), Catalog.ValuesFor(Holiday, null));
        Assert.Equal(new("Create-a-Sim", "CAS", "Long hair", null), Catalog.ValuesFor(LongHair, null));
    }

    [Fact]
    public void Colours_BelongToTheCategory_AndSubcategoriesShowTheirs()
    {
        Assert.Equal(CategoryColors.Amber, Catalog.ColorOf(Xmas));
        Assert.Null(Catalog.ColorOf(LongHair)); // under a built-in category: its colour
        Assert.Equal(CategoryColors.Slate, new CategoryCatalog([new(Holiday, "Holiday", Color: "#123456")]).ColorOf(Holiday));
    }

    [Fact]
    public void AnAssignment_Wins_UnlessItsCategoryIsGone()
    {
        Assert.Equal(Kitchen, Catalog.Resolve(Kitchen, Category.BuildBuy, null));
        Assert.Equal(new CategoryKey(Category.CreateASim, CasSubcategory.Hair), Catalog.Resolve(CategoryKey.Custom(99), Category.CreateASim, CasSubcategory.Hair));
        Assert.Equal(new CategoryKey(Category.BuildBuy), Catalog.Resolve(null, Category.BuildBuy, null));
    }

    [Theory]
    [InlineData("hair", true, "Another subcategory already uses the folder name “hair”.")] // a built-in sibling under CAS
    [InlineData("  ", true, "A name needs at least one letter or digit.")]
    [InlineData("build/buy", false, "Another category already uses the folder name “build-buy”.")]
    [InlineData("holiday", false, "Another category already uses the folder name “holiday”.")]
    public void OwnNames_FollowTheSameRules_AsBuiltInOnes(string name, bool underCas, string problem)
    {
        var key = CategoryKey.Custom(10);
        var catalog = Catalog.With(new CategoryEntry(key, name, Parent: underCas ? Cas : null));

        Assert.Equal(problem, catalog.NameProblem(key));
        Assert.False(catalog.IsValid);
    }

    [Fact]
    public void ACategoryWithoutAShortName_UsesItsName_SoThatMustBeUniqueForCat()
    {
        var catalog = Catalog.With(new CategoryEntry(CategoryKey.Custom(10), "BB"));

        Assert.Equal("Another category already uses the short name “BB”.", catalog.ShortNameProblem(CategoryKey.Custom(10)));
    }

    [Fact]
    public void ASubcategoryOfASubcategory_IsACategoryOfItsOwn()
    {
        var catalog = Catalog.With(new CategoryEntry(CategoryKey.Custom(10), "Deep", Parent: Xmas));

        Assert.Null(catalog.ParentOf(CategoryKey.Custom(10)));
        Assert.Contains(CategoryKey.Custom(10), catalog.Keys);
    }

    [Fact]
    public void Deleting_TakesTheSubcategoriesWithIt()
    {
        var catalog = Catalog.Without(Holiday);

        Assert.DoesNotContain(Holiday, catalog.Keys);
        Assert.DoesNotContain(Xmas, catalog.Keys);
        Assert.Contains(Kitchen, catalog.Keys);
    }

    [Theory]
    [InlineData("CreateASim/Hair")]
    [InlineData("custom:12")]
    public void Keys_RoundTrip(string code)
    {
        Assert.True(CategoryKey.TryParse(code, out var key));
        Assert.Equal(code, key.Code);
        Assert.False(CategoryKey.TryParse("custom:0", out _));
        Assert.False(CategoryKey.TryParse("custom:x", out _));
    }
}
