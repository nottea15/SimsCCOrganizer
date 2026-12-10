using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>
/// The validator judges a plan on its own, by replaying its steps: these hand-made plans each break one rule
/// (the planner never makes them; the property tests check that).
/// </summary>
public sealed class PlanValidatorTests
{
    private static readonly OrganizeItem Bob = Package(@"x\bob.package", Category.CreateASim, "simsTrouble");
    private static readonly OrganizeItem PhysicsScript = Script(@"x\physics.ts4script", "PixelPeach");
    private static readonly OrganizeItem PhysicsPackage = Package(@"x\physics.package", Category.Tuning, "PixelPeach");
    private static readonly OrganizeItem Lot = Other(@"x\0x1!0x2.trayitem", FileKind.TrayItem, Category.TrayItem);
    private static readonly OrganizeItem Config = Other("Resource.cfg", FileKind.Config, Category.Config);

    private static IReadOnlyList<PlanViolation> Validate(IReadOnlyList<OrganizeItem> items, params PlannedStep[] steps) =>
        PlanValidator.Validate(items, steps, maxPackageDepth: 2, new PlanWorld(items).Disk);

    private static PlannedStep Move(string from, string to) => new(StepAction.Move, from, to);

    private static PlannedStep Folder(string path) => new(StepAction.CreateDirectory, path);

    [Fact]
    public void AGoodPlan_HasNoViolations() =>
        Assert.Empty(Validate([Bob], Folder(@"Mods\Hair"), Move(@"Mods\x\bob.package", @"Mods\Hair\bob.package")));

    [Fact]
    public void ScriptsDeeperThanOneFolder() =>
        AssertBroken(PlanRule.ScriptDepth, Validate([PhysicsScript],
            Folder(@"Mods\a"), Folder(@"Mods\a\b"), Move(@"Mods\x\physics.ts4script", @"Mods\a\b\physics.ts4script")));

    [Fact]
    public void PackagesDeeperThanResourceCfgAllows() =>
        AssertBroken(PlanRule.PackageDepth, Validate([Bob],
            Folder(@"Mods\a"), Folder(@"Mods\a\b"), Folder(@"Mods\a\b\c"), Move(@"Mods\x\bob.package", @"Mods\a\b\c\bob.package")));

    [Fact]
    public void AScriptSeparatedFromItsPackage() =>
        AssertBroken(PlanRule.ScriptPair, Validate([PhysicsScript, PhysicsPackage],
            Folder(@"Mods\s"), Move(@"Mods\x\physics.ts4script", @"Mods\s\physics.ts4script")));

    [Fact]
    public void TwoFilesInOnePlace() =>
        AssertBroken(PlanRule.Collision, Validate([Bob, PhysicsPackage], Move(@"Mods\x\physics.package", @"Mods\x\bob.package")));

    [Fact]
    public void ResourceCfgMoved() =>
        AssertBroken(PlanRule.ResourceCfg, Validate([Config], Folder(@"Mods\a"), Move(@"Mods\Resource.cfg", @"Mods\a\Resource.cfg")));

    [Theory]
    [InlineData(@"Mods\..\..\Desktop\bob.package")]
    [InlineData(@"C:\Temp\bob.package")]
    [InlineData(@"Mods_Disabled\bob.package")]
    [InlineData(@"Saves\bob.package")]
    public void LeavingModsAndTray(string target) =>
        AssertBroken(PlanRule.OutsideMods, Validate([Bob], Move(@"Mods\x\bob.package", target)));

    [Fact]
    public void ATrayFileMovedWithinMods() =>
        AssertBroken(PlanRule.Tray, Validate([Lot], Folder(@"Mods\a"), Move(@"Mods\x\0x1!0x2.trayitem", @"Mods\a\0x1!0x2.trayitem")));

    [Fact]
    public void ModsMovedIntoTray() =>
        AssertBroken(PlanRule.Tray, Validate([Bob], Folder("Tray"), Move(@"Mods\x\bob.package", @"Tray\bob.package")));

    [Fact]
    public void AMoveIntoAFolderThatWontExist() =>
        AssertBroken(PlanRule.MissingFolder, Validate([Bob], Move(@"Mods\x\bob.package", @"Mods\Hair\bob.package")));

    [Fact]
    public void AFileMovedTwice() =>
        AssertBroken(PlanRule.MovedTwice, Validate([Bob],
            Folder(@"Mods\a"), Move(@"Mods\x\bob.package", @"Mods\a\bob.package"), Move(@"Mods\a\bob.package", @"Mods\x\bob.package")));

    [Fact]
    public void AMoveOfSomethingThatIsntThere() =>
        AssertBroken(PlanRule.UnknownFile, Validate([Bob], Move(@"Mods\x\ghost.package", @"Mods\ghost.package")));

    [Fact]
    public void ATrashStep_OrganizeNeverDeletes() =>
        AssertBroken(PlanRule.Delete, Validate([Bob], new PlannedStep(StepAction.Trash, @"Mods\x\bob.package")));

    private static void AssertBroken(PlanRule rule, IReadOnlyList<PlanViolation> violations)
    {
        var violation = Assert.Single(violations);
        Assert.Equal(rule, violation.Rule);
        Assert.False(string.IsNullOrWhiteSpace(violation.Message));
    }
}
