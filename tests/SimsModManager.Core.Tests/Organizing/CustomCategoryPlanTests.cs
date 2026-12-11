using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Organizing;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>Files the user put in a category of their own (Feature D): organize sorts them by it.</summary>
public sealed class CustomCategoryPlanTests
{
    private static readonly CategoryKey Kitchen = CategoryKey.Custom(2);
    private static readonly CategoryKey Holiday = CategoryKey.Custom(3);
    private static readonly CategoryKey Xmas = CategoryKey.Custom(4);

    private static readonly CategoryCatalog Catalog = new(
    [
        new(Kitchen, "Kitchen", Parent: new(Category.BuildBuy)),
        new(Holiday, "Holiday", "Hol"),
        new(Xmas, "Christmas", Parent: Holiday, Folder: "My Xmas"),
    ]);

    [Fact]
    public void AssignedFiles_GoToTheirCategorysFolders()
    {
        var world = new PlanWorld(
        [
            Package("sofa.package", Category.BuildBuy, "Pierisim") with { Assigned = Kitchen },
            Package("lights.package", Category.BuildBuy, "Pierisim") with { Assigned = Holiday },
            Package("tree.package", Category.BuildBuy, "Pierisim") with { Assigned = Xmas },
            Package("lamp.package", Category.BuildBuy, "Pierisim"),
        ]);
        var options = new OrganizeOptions(FolderTemplate.CategorySubcategory) { Categories = Catalog };

        var plan = world.Plan(options);

        Assert.Empty(plan.Violations);
        Assert.Equal(
            [Mods(@"Build-Buy\Kitchen\sofa.package"), Mods(@"Build-Buy\lamp.package"), Mods(@"Holiday\lights.package"), Mods(@"My Xmas\tree.package")],
            plan.Moves.Select(m => m.To).Order(StringComparer.Ordinal));
        world.Apply(plan);
        Assert.Empty(world.Plan(options).Moves);
    }

    [Fact]
    public void TheFlatTemplate_UsesTheShortNameAndTheSubcategory()
    {
        var world = new PlanWorld([Package("sofa.package", Category.BuildBuy, "Pierisim") with { Assigned = Kitchen }]);

        var plan = world.Plan(new OrganizeOptions(FolderTemplate.FlatCategoryCreator) { Categories = Catalog });

        Assert.Equal(Mods(@"BB_Kitchen\Pierisim\sofa.package"), Assert.Single(plan.Moves).To);
    }

    [Fact]
    public void AFileOfADeletedCategory_GoesBackToWhatWasDetected()
    {
        var world = new PlanWorld([Package("sofa.package", Category.BuildBuy, "Pierisim") with { Assigned = CategoryKey.Custom(99) }]);

        var plan = world.Plan(new OrganizeOptions(FolderTemplate.CategoryCreator) { Categories = Catalog });

        Assert.Equal(Mods(@"Build-Buy\Pierisim\sofa.package"), Assert.Single(plan.Moves).To);
    }
}
