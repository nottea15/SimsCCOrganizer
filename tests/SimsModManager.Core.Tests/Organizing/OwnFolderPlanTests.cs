using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Organizing;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>A category's own folder (Feature F): "Mods\CC Hair is my Hair folder".</summary>
public sealed class OwnFolderPlanTests
{
    private static readonly CategoryKey Cas = new(Category.CreateASim);
    private static readonly CategoryKey Hair = new(Category.CreateASim, CasSubcategory.Hair);

    private static OrganizeOptions With(FolderTemplate template, params CategoryEntry[] entries) =>
        new(template) { Categories = new CategoryCatalog(entries) };

    [Fact]
    public void FilesGoIntoTheOwnFolder_WithCreatorFoldersInside()
    {
        var world = new PlanWorld(
        [
            Package("hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package("top.package", Category.CreateASim, "simsTrouble", CasSubcategory.Top),
        ]);

        var plan = world.Plan(With(FolderTemplate.CategoryCreator, new CategoryEntry(Hair, null, Folder: "CC Hair")));

        Assert.Empty(plan.Violations);
        Assert.Equal(
            [(Mods(@"CC Hair\simsTrouble\hair.package"), MoveReason.OwnFolder), (Mods(@"Create-a-Sim\simsTrouble\top.package"), MoveReason.Template)],
            plan.Moves.Select(m => (m.To, m.Reason)).OrderBy(m => m.To, StringComparer.Ordinal));
    }

    [Fact]
    public void ACategorysFolder_KeepsTheTemplatesSubcategoryLevel_AndASubcategorysFolderWins()
    {
        var world = new PlanWorld(
        [
            Package("hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package("top.package", Category.CreateASim, "simsTrouble", CasSubcategory.Top),
        ]);

        var plan = world.Plan(With(FolderTemplate.CategorySubcategory, new(Cas, null, Folder: "CC"), new(Hair, null, Folder: @"CC\My hair")));

        Assert.Equal(
            [Mods(@"CC\My hair\hair.package"), Mods(@"CC\Tops\top.package")],
            plan.Moves.Select(m => m.To).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FilesAlreadyAnywhereInTheFolder_Stay_ButNotThoseOfADeeperFolderOfAnotherCategory()
    {
        var world = new PlanWorld(
        [
            Package(@"CC\loose hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package(@"CC\old\top.package", Category.CreateASim, "simsTrouble", CasSubcategory.Top),
            Package(@"CC\My hair\top in hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Top),
        ]);
        var options = With(FolderTemplate.CategoryCreator, new(Cas, null, Folder: "CC"), new(Hair, null, Folder: @"CC\My hair"));

        var plan = world.Plan(options);

        Assert.Equal(
            [(Mods(@"CC\My hair\top in hair.package"), Mods(@"CC\simsTrouble\top in hair.package")), (Mods(@"CC\loose hair.package"), Mods(@"CC\My hair\simsTrouble\loose hair.package"))],
            plan.Moves.Select(m => (m.From, m.To)).OrderBy(m => m.From, StringComparer.Ordinal));
        world.Apply(plan);
        Assert.Empty(world.Plan(options).Moves); // organizing twice changes nothing
    }

    [Fact]
    public void ALockedOwnFolder_KeepsItsFiles_AndNewOnesStillGoIn()
    {
        var world = new PlanWorld(
        [
            Package(@"CC Hair\old.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package("new.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
        ]);

        var plan = world.Plan(With(FolderTemplate.CategoryCreator, new CategoryEntry(Hair, null, Folder: "CC Hair")) with { Locks = new LockSet(["CC Hair"], []) });

        Assert.Empty(plan.Violations);
        Assert.Equal(Mods(@"CC Hair\simsTrouble\new.package"), Assert.Single(plan.Moves).To);
    }

    [Fact]
    public void ATooDeepFolder_IsCutToTheDepthTheGameLoads_AndStaysStable()
    {
        var world = new PlanWorld([Package("hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair)]);
        var options = With(FolderTemplate.CategoryCreator, new CategoryEntry(Hair, null, Folder: @"a\b\c")) with { MaxPackageDepth = 2 };

        var plan = world.Plan(options);

        Assert.Empty(plan.Violations);
        Assert.Equal(Mods(@"a\b\hair.package"), Assert.Single(plan.Moves).To);
        world.Apply(plan);
        Assert.Empty(world.Plan(options).Moves);
    }

    [Fact]
    public void ScriptMods_HaveNoOwnFolder()
    {
        var catalog = new CategoryCatalog([new(new(Category.ScriptMod), null, Folder: "My scripts")]);

        Assert.Null(catalog.OwnFolderOf(new(Category.ScriptMod)));
        Assert.True(catalog.IsEmpty);
    }
}
