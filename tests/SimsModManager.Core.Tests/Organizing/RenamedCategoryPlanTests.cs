using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>Renamed categories (Feature C): organize uses the user's names for folders, and moves what is already sorted.</summary>
public sealed class RenamedCategoryPlanTests
{
    private static readonly CategoryCatalog Renamed = new(
    [
        new(new(Category.CreateASim), "CAS", "Sims"),
        new(new(Category.CreateASim, CasSubcategory.Hair), "Hairstyles"),
        new(new(Category.BuildBuy), "Build/Buy"),
        new(new(Category.ScriptMod), "Scripts"),
    ]);

    [Fact]
    public void FilesGoToTheRenamedFolders()
    {
        var world = new PlanWorld(
        [
            Package("hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package("sofa.package", Category.BuildBuy, "Pierisim"),
        ]);

        var plan = world.Plan(new OrganizeOptions(FolderTemplate.CategorySubcategory) { Categories = Renamed });

        Assert.Empty(plan.Violations);
        Assert.Equal(
            [Mods(@"Build-Buy\sofa.package"), Mods(@"CAS\Hairstyles\hair.package")],
            plan.Moves.Select(m => m.To).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheFlatTemplate_UsesTheShortName()
    {
        var world = new PlanWorld([Package("hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair)]);

        var plan = world.Plan(new OrganizeOptions(FolderTemplate.FlatCategoryCreator) { Categories = Renamed });

        Assert.Equal(Mods(@"Sims_Hairstyles\simsTrouble\hair.package"), Assert.Single(plan.Moves).To);
    }

    [Fact]
    public void FilesSortedUnderTheOldName_MoveToTheNewOne_AndTheOldFolderIsTidiedAway()
    {
        var world = new PlanWorld(
        [
            Package(@"Create-a-Sim\simsTrouble\hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package(@"Build-Buy\Pierisim\sofa.package", Category.BuildBuy, "Pierisim"),
        ]);
        var options = new OrganizeOptions(FolderTemplate.CategoryCreator) { Categories = Renamed };

        var plan = world.Plan(options);

        Assert.Empty(plan.Violations);
        Assert.Equal(Mods(@"CAS\simsTrouble\hair.package"), Assert.Single(plan.Moves).To); // Build/Buy's folder is still "Build-Buy"
        Assert.Contains(plan.Operation.Steps, s => s.Action == StepAction.DeleteDirectoryIfEmpty && s.Source == Mods("Create-a-Sim"));
        world.Apply(plan);
        Assert.Empty(world.Plan(options).Moves); // stable under the new names
    }

    [Fact]
    public void ATooDeepScript_GoesToTheRenamedScriptFolder()
    {
        var world = new PlanWorld([Script(@"a\b\mc_cmd_center.ts4script", "Deaderpool")]);

        var plan = world.Plan(new OrganizeOptions(FolderTemplate.CategoryCreator) { Categories = Renamed });

        Assert.Equal(Mods(@"Scripts – Deaderpool\mc_cmd_center.ts4script"), Assert.Single(plan.Moves).To);
    }
}
