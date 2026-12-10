using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>Where organize puts each file, by template and by the game's placement rules.</summary>
public sealed class OrganizePlannerTests
{
    private static readonly OrganizeOptions ByCategoryCreator = new(FolderTemplate.CategoryCreator);

    private static OrganizeMove MoveOf(OrganizePlan plan, string from) =>
        Assert.Single(plan.Moves, m => m.From == Mods(from));

    [Fact]
    public void FilesGoWhereTheTemplateSays_InOneUndoableBatch()
    {
        var world = new PlanWorld(
        [
            Package(@"new stuff dec\simsTrouble_WavyBob_Hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package("Pierisim_Sofa.package", Category.BuildBuy, "Pierisim"),
        ]);

        var plan = world.Plan(ByCategoryCreator);

        Assert.Empty(plan.Violations);
        Assert.True(plan.IsExecutable);
        Assert.Equal(OperationKind.Organize, plan.Operation.Kind);
        Assert.Equal("Organized 2 files (Category / Creator)", plan.Operation.Description);
        Assert.Equal(
        [
            new PlannedStep(StepAction.CreateDirectory, @"Mods\Create-a-Sim"),
            new PlannedStep(StepAction.CreateDirectory, @"Mods\Create-a-Sim\simsTrouble"),
            new PlannedStep(StepAction.CreateDirectory, @"Mods\Build-Buy"),
            new PlannedStep(StepAction.CreateDirectory, @"Mods\Build-Buy\Pierisim"),
            new PlannedStep(StepAction.Move, @"Mods\new stuff dec\simsTrouble_WavyBob_Hair.package", @"Mods\Create-a-Sim\simsTrouble\simsTrouble_WavyBob_Hair.package"),
            new PlannedStep(StepAction.Move, @"Mods\Pierisim_Sofa.package", @"Mods\Build-Buy\Pierisim\Pierisim_Sofa.package"),
            new PlannedStep(StepAction.DeleteDirectoryIfEmpty, @"Mods\new stuff dec"), // the folder it emptied
        ],
        plan.Operation.Steps);
        Assert.Equal(MoveReason.Template, MoveOf(plan, "Pierisim_Sofa.package").Reason);
    }

    [Fact]
    public void AFileAlreadyInItsFolder_Stays()
    {
        var world = new PlanWorld([Package(@"Build-Buy\Pierisim\Pierisim_Sofa.package", Category.BuildBuy, "Pierisim")]);

        var plan = world.Plan(ByCategoryCreator);

        Assert.Empty(plan.Operation.Steps);
        Assert.Empty(plan.Moves);
    }

    [Fact]
    public void FolderCase_DoesNotMatter_BecauseWindowsIgnoresIt() =>
        Assert.Empty(new PlanWorld([Package(@"build-buy\PIERISIM\Pierisim_Sofa.package", Category.BuildBuy, "Pierisim")]).Plan(ByCategoryCreator).Moves);

    [Theory]
    [InlineData(true, @"Mods\Build-Buy\_Unknown Creator\sofa.package")]
    [InlineData(false, @"Mods\Build-Buy\sofa.package")]
    public void UnknownCreators_GoToTheirOwnFolder_UnlessTurnedOff(bool unknownFolder, string target)
    {
        var plan = new PlanWorld([Package(@"x\sofa.package")]).Plan(ByCategoryCreator with { UnknownCreatorFolder = unknownFolder });

        Assert.Equal(target, MoveOf(plan, @"x\sofa.package").To);
    }

    [Fact]
    public void OneCreator_OneFolder_InTheMostCommonSpelling()
    {
        var plan = new PlanWorld(
        [
            Package("a.package", creator: "simsTrouble"),
            Package("b.package", creator: "simsTrouble"),
            Package("c.package", creator: "SIMSTROUBLE"),
        ]).Plan(ByCategoryCreator);

        Assert.All(plan.Moves, m => Assert.StartsWith(@"Mods\Build-Buy\simsTrouble\", m.To, StringComparison.Ordinal));
    }

    [Fact]
    public void SameNames_GetANumber_AndNothingIsOverwritten()
    {
        var plan = new PlanWorld(
        [
            Package(@"Build-Buy\Velvet CC\heels.package", creator: "Velvet CC"), // already there: stays, keeps its name
            Package(@"old\heels.package", creator: "Velvet CC"),
            Package(@"new\heels.package", creator: "Velvet CC"),
        ]).Plan(ByCategoryCreator);

        Assert.Equal(@"Mods\Build-Buy\Velvet CC\heels (2).package", MoveOf(plan, @"new\heels.package").To);
        Assert.Equal(@"Mods\Build-Buy\Velvet CC\heels (3).package", MoveOf(plan, @"old\heels.package").To);
        Assert.All(plan.Moves, m => Assert.True(m.Renamed));
        Assert.Equal(2, plan.RenamedCount);
    }

    [Fact]
    public void AFileOnDiskThatIsntInTheLibrary_IsNotOverwrittenEither()
    {
        var world = new PlanWorld([Package(@"x\sofa.package", creator: "Pierisim")], @"Mods\Build-Buy\Pierisim\sofa.package");

        Assert.Equal(@"Mods\Build-Buy\Pierisim\sofa (2).package", MoveOf(world.Plan(ByCategoryCreator), @"x\sofa.package").To);
    }

    [Fact]
    public void Scripts_GoOneFolderDeep_AndTheirPackageGoesWithThem()
    {
        var plan = new PlanWorld(
        [
            Script(@"SCRIPTS!!\old\pp_hairphysics.ts4script", "PixelPeach"),
            Package(@"SCRIPTS!!\old\pp_hairphysics.package", Category.Tuning, "PixelPeach"),
            Package(@"SCRIPTS!!\old\pp_other.package", Category.Tuning, "PixelPeach"), // not its pair: follows the template
        ]).Plan(ByCategoryCreator);

        Assert.Empty(plan.Violations);
        var script = MoveOf(plan, @"SCRIPTS!!\old\pp_hairphysics.ts4script");
        Assert.Equal((@"Mods\Script Mods – PixelPeach\pp_hairphysics.ts4script", MoveReason.ScriptFolder), (script.To, script.Reason));
        var pair = MoveOf(plan, @"SCRIPTS!!\old\pp_hairphysics.package");
        Assert.Equal((@"Mods\Script Mods – PixelPeach\pp_hairphysics.package", MoveReason.KeptWithScript), (pair.To, pair.Reason));
        Assert.Equal(@"Mods\Gameplay & Tuning\PixelPeach\pp_other.package", MoveOf(plan, @"SCRIPTS!!\old\pp_other.package").To);
        Assert.Contains(new PlannedStep(StepAction.DeleteDirectoryIfEmpty, @"Mods\SCRIPTS!!\old"), plan.Operation.Steps);
        Assert.Contains(new PlannedStep(StepAction.DeleteDirectoryIfEmpty, @"Mods\SCRIPTS!!"), plan.Operation.Steps);
    }

    [Fact]
    public void Scripts_WithoutACreator_OrUnderATemplateWithoutCreators_GoToScriptMods()
    {
        var unknown = new PlanWorld([Script(@"x\y\mc_cmd_center.ts4script")]).Plan(ByCategoryCreator);
        var noCreators = new PlanWorld([Script(@"x\y\mc_cmd_center.ts4script", "Deaderpool")]).Plan(new OrganizeOptions(FolderTemplate.CategorySubcategory));

        Assert.Equal(@"Mods\Script Mods\mc_cmd_center.ts4script", Assert.Single(unknown.Moves).To);
        Assert.Equal(@"Mods\Script Mods\mc_cmd_center.ts4script", Assert.Single(noCreators.Moves).To);
    }

    [Fact]
    public void AScriptTheGameAlreadyLoads_StaysInItsFolder_WithItsPackage()
    {
        // MCCC reads mc_settings.cfg from its scripts' folder: moving the scripts away would quietly reset the user's
        // settings. So scripts are only moved to rescue them from too deep, where the game doesn't load them anyway.
        var plan = new PlanWorld(
        [
            Script(@"MCCC\mc_cmd_center.ts4script", "Deaderpool"),
            Package(@"MCCC\mc_cmd_center.package", Category.Tuning, "Deaderpool"),
            Other(@"MCCC\mc_settings.cfg", FileKind.Config, Category.Config),
            Script("ww_core.ts4script", "Turbodriver"),
        ]).Plan(ByCategoryCreator);

        Assert.Empty(plan.Moves);
        Assert.Empty(plan.Violations);
    }

    [Fact]
    public void AScriptOneFolderDeep_StillMovesUp_WhenResourceCfgAllowsNoFolders()
    {
        var plan = new PlanWorld(
        [
            Script(@"MCCC\mc_cmd_center.ts4script", "Deaderpool"),
            Package(@"MCCC\mc_cmd_center.package", Category.Tuning, "Deaderpool"),
        ]).Plan(ByCategoryCreator with { MaxPackageDepth = 0 });

        Assert.Empty(plan.Violations);
        Assert.Equal(@"Mods\mc_cmd_center.ts4script", MoveOf(plan, @"MCCC\mc_cmd_center.ts4script").To);
        Assert.Equal(@"Mods\mc_cmd_center.package", MoveOf(plan, @"MCCC\mc_cmd_center.package").To);
    }

    [Fact]
    public void AScriptAndItsPackage_ShareOneNumber_WhenEitherNameIsTaken()
    {
        var plan = new PlanWorld(
        [
            Package(@"Script Mods – PixelPeach\physics.package", Category.Tuning, "PixelPeach"), // a different file, already there
            Script(@"x\y\physics.ts4script", "PixelPeach"),
            Package(@"x\y\physics.package", Category.Tuning, "PixelPeach"),
        ]).Plan(ByCategoryCreator);

        Assert.Equal(@"Mods\Script Mods – PixelPeach\physics (2).ts4script", MoveOf(plan, @"x\y\physics.ts4script").To);
        Assert.Equal(@"Mods\Script Mods – PixelPeach\physics (2).package", MoveOf(plan, @"x\y\physics.package").To);
        Assert.Empty(plan.Violations);
    }

    [Fact]
    public void TrayFiles_GoToTray()
    {
        var plan = new PlanWorld([Other(@"lots\0x1!0x2.trayitem", FileKind.TrayItem, Category.TrayItem)]).Plan(ByCategoryCreator);

        Assert.Equal(new PlannedStep(StepAction.CreateDirectory, "Tray"), plan.Operation.Steps[0]);
        var move = MoveOf(plan, @"lots\0x1!0x2.trayitem");
        Assert.Equal((@"Tray\0x1!0x2.trayitem", MoveReason.Tray), (move.To, move.Reason));
    }

    [Fact]
    public void TrayFiles_StayPut_WhenTurnedOff_OrWhenTrayHasThatNameAlready()
    {
        var item = Other(@"lots\0x1!0x2.trayitem", FileKind.TrayItem, Category.TrayItem);

        Assert.Empty(new PlanWorld([item]).Plan(ByCategoryCreator with { MoveTrayFiles = false }).Moves);
        Assert.Empty(new PlanWorld([item], @"Tray\0x1!0x2.trayitem").Plan(ByCategoryCreator).Moves); // a renamed tray file would break its links
    }

    [Theory]
    [InlineData("Resource.cfg", FileKind.Config, Category.Config, FileProblems.None)]
    [InlineData(@"x\Pack.zip", FileKind.Archive, Category.Archive, FileProblems.UnextractedArchive)]
    [InlineData(@"x\readme.txt", FileKind.Junk, Category.Junk, FileProblems.None)]
    [InlineData(@"x\broken.package", FileKind.Package, Category.Corrupt, FileProblems.Corrupt)]
    [InlineData(@"x\locked.package", FileKind.Package, Category.BuildBuy, FileProblems.Unreadable)] // can't trust what we know about it
    [InlineData(@"x\empty.package", FileKind.Package, Category.Unknown, FileProblems.EmptyFile)]
    [InlineData(@"x\broken.ts4script", FileKind.Script, Category.ScriptMod, FileProblems.Corrupt)]
    public void SomeFiles_NeverMove(string path, FileKind kind, Category category, FileProblems problems)
    {
        var item = new OrganizeItem(path, kind, FileClassification.Of(category), problems, "Someone");

        Assert.Empty(new PlanWorld([item]).Plan(ByCategoryCreator).Operation.Steps);
    }

    [Fact]
    public void AScriptThatStays_KeepsItsPackage()
    {
        var plan = new PlanWorld(
        [
            new OrganizeItem(@"x\y\physics.ts4script", FileKind.Script, FileClassification.Of(Category.ScriptMod), FileProblems.Corrupt, "PixelPeach"),
            Package(@"x\y\physics.package", Category.Tuning, "PixelPeach"),
        ]).Plan(ByCategoryCreator);

        Assert.Empty(plan.Moves);
    }

    [Fact]
    public void TheResourceCfgLimit_CutsDeepTemplates()
    {
        var deep = new OrganizeOptions(FolderTemplate.Parse("CC/{Category}/{Subcategory}/{Creator}"), MaxPackageDepth: 2);

        var plan = new PlanWorld([Package("bob.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair)]).Plan(deep);

        Assert.Equal(@"Mods\CC\Create-a-Sim\bob.package", Assert.Single(plan.Moves).To);
    }

    [Fact]
    public void ALimitOfZero_KeepsEverythingInMods_ScriptsToo()
    {
        var plan = new PlanWorld(
        [
            Package(@"a\bob.package", Category.CreateASim, "simsTrouble"),
            Script(@"a\b\physics.ts4script", "PixelPeach"),
            Package(@"a\b\physics.package", Category.Tuning, "PixelPeach"),
        ]).Plan(ByCategoryCreator with { MaxPackageDepth = 0 });

        Assert.Empty(plan.Violations);
        Assert.All(plan.Moves, m => Assert.Equal("Mods", Path.GetDirectoryName(m.To)));
    }

    [Fact]
    public void PlanningAgain_AfterApplying_ChangesNothing()
    {
        var world = new PlanWorld(
        [
            Package(@"a\heels.package", creator: "Velvet CC"),
            Package(@"b\heels.package", creator: "Velvet CC"),
            Script(@"c\d\physics.ts4script", "PixelPeach"),
            Package(@"c\d\physics.package", Category.Tuning, "PixelPeach"),
            Package(@"e\bob.package", Category.CreateASim, null, CasSubcategory.Hair),
        ]);
        world.Apply(world.Plan(ByCategoryCreator));

        var again = world.Plan(ByCategoryCreator);

        Assert.Empty(again.Operation.Steps);
        Assert.False(world.HasFolder(@"Mods\a"));
    }
}
