using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>Locked files and folders: organize leaves them where they are, and the validator holds it to that.</summary>
public sealed class LockedPlanTests
{
    private static readonly OrganizeOptions ByCategoryCreator = new(FolderTemplate.CategoryCreator);

    [Fact]
    public void ALockedFile_Stays_AndTheRestIsOrganized()
    {
        var world = new PlanWorld(
        [
            Package(@"new stuff dec\favourite_lamp.package", Category.BuildBuy, "Pierisim") with { Locked = true },
            Package(@"new stuff dec\sofa.package", Category.BuildBuy, "Pierisim"),
        ]);

        var plan = world.Plan(ByCategoryCreator);

        Assert.Empty(plan.Violations);
        Assert.Equal([Mods(@"new stuff dec\sofa.package")], plan.Moves.Select(m => m.From));
        Assert.DoesNotContain(plan.Operation.Steps, s => s.Action == StepAction.DeleteDirectoryIfEmpty); // the lamp keeps it
    }

    [Fact]
    public void EverythingInALockedFolder_Stays_SubfoldersToo_EvenIfTheItemsDontSaySo()
    {
        var world = new PlanWorld(
        [
            Package(@"My Hair Collection\bob.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package(@"My Hair Collection\Long\afro.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package(@"My Hair Collection 2\top.package", Category.CreateASim, "simsTrouble", CasSubcategory.Top),
        ]);

        var plan = world.Plan(ByCategoryCreator with { Locks = new LockSet(["my hair collection"], []) });

        Assert.Empty(plan.Violations);
        Assert.Equal([Mods(@"My Hair Collection 2\top.package")], plan.Moves.Select(m => m.From));
    }

    [Fact]
    public void AScriptAndItsPackage_StayTogether_WhenEitherIsLocked()
    {
        var world = new PlanWorld(
        [
            Script(@"a\b\poses\pose_player.ts4script", "PixelPeach"),
            Package(@"a\b\poses\pose_player.package", Category.Tuning, "PixelPeach") with { Locked = true },
        ]);

        var plan = world.Plan(ByCategoryCreator);

        Assert.Empty(plan.Moves); // the script is too deep to load, but its package is locked: neither moves
        Assert.Empty(plan.Violations);
    }

    [Fact]
    public void ALockedTrayFile_StaysInMods() =>
        Assert.Empty(new PlanWorld([Other(@"x\0x1!0x2.trayitem", FileKind.TrayItem, Category.TrayItem) with { Locked = true }])
            .Plan(ByCategoryCreator).Moves);

    [Fact]
    public void FilesMayMoveIntoALockedFolder_AndWhatWasThereStays()
    {
        var world = new PlanWorld(
        [
            Package(@"Create-a-Sim\simsTrouble\old_hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
            Package(@"new stuff dec\simsTrouble_WavyBob_Hair.package", Category.CreateASim, "simsTrouble", CasSubcategory.Hair),
        ]);

        var plan = world.Plan(ByCategoryCreator with { Locks = new LockSet([@"Create-a-Sim\simsTrouble"], []) });

        Assert.Empty(plan.Violations);
        var move = Assert.Single(plan.Moves);
        Assert.Equal(Mods(@"Create-a-Sim\simsTrouble\simsTrouble_WavyBob_Hair.package"), move.To);
    }

    [Fact]
    public void TheValidator_RefusesToMoveALockedFile_OnItsOwnOrByItsFolder()
    {
        var lamp = Package(@"x\lamp.package") with { Locked = true };
        var sofa = Package(@"kept\sofa.package");
        var world = new PlanWorld([lamp, sofa]);
        PlannedStep[] steps =
        [
            new(StepAction.Move, Mods(@"x\lamp.package"), Mods("lamp.package")),
            new(StepAction.Move, Mods(@"kept\sofa.package"), Mods("sofa.package")),
        ];

        var violations = PlanValidator.Validate([lamp, sofa], steps, 5, world.Disk, new LockSet(["kept"], []));

        Assert.Equal([Mods(@"x\lamp.package"), Mods(@"kept\sofa.package")], violations.Where(v => v.Rule == PlanRule.Locked).Select(v => v.Path));
    }

    [Fact]
    public void TheValidator_RefusesToRemoveALockedFolder()
    {
        var world = new PlanWorld([Package(@"x\lamp.package")], Mods(@"kept\inner\readme.txt"));
        PlannedStep[] steps = [new(StepAction.DeleteDirectoryIfEmpty, Mods(@"kept\inner"))];

        var violation = Assert.Single(PlanValidator.Validate(world.Items, steps, 5, world.Disk, new LockSet(["kept"], [])));

        Assert.Equal(PlanRule.Locked, violation.Rule);
    }
}
