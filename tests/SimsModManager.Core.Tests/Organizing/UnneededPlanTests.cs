using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using SimsModManager.TestKit;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>"Remove unneeded files and empty folders": readmes and pictures to the trash, empty folders removed.</summary>
public sealed class UnneededPlanTests
{
    private static readonly OrganizeOptions ByCategoryCreator = new(FolderTemplate.CategoryCreator);
    private static readonly OrganizeOptions Tidy = ByCategoryCreator with { RemoveUnneeded = true };

    private static PlanWorld World() => new PlanWorld(
    [
        Package(@"new stuff\sofa.package", Category.BuildBuy, "Pierisim"),
        Other(@"new stuff\readme.txt", FileKind.Junk, Category.Junk),
        Other(@"new stuff\preview.png", FileKind.Junk, Category.Junk),
        Other(@"kept\notes.txt", FileKind.Junk, Category.Junk) with { Locked = true },
        Script(@"mccc\mc_cmd_center.ts4script", "Deaderpool"),
        Other(@"mccc\mc_settings.ini", FileKind.Junk, Category.Junk), // a script mod's settings
        Other("Resource.cfg", FileKind.Config, Category.Config),
    ]).WithFolder(@"Mods\old\empty").WithFolder(@"Mods\old\also empty");

    [Fact]
    public void Off_UnneededFilesAndEmptyFolders_Stay()
    {
        var plan = World().Plan(ByCategoryCreator);

        Assert.Empty(plan.Violations);
        Assert.Empty(plan.Trashed);
        Assert.DoesNotContain(plan.Operation.Steps, s => s.Action == StepAction.Trash);
        Assert.DoesNotContain(plan.RemovedFolders, f => f.StartsWith(@"Mods\old", StringComparison.Ordinal));
    }

    [Fact]
    public void On_ReadmesAndPicturesGoToTheTrash_AndEmptyFoldersAreRemoved_ButNotLockedOrScriptOnes()
    {
        var world = World();

        var plan = world.Plan(Tidy);

        Assert.Empty(plan.Violations);
        Assert.Equal([Mods(@"new stuff\preview.png"), Mods(@"new stuff\readme.txt")], plan.Trashed);
        Assert.Equal(
            [Mods(@"new stuff\preview.png"), Mods(@"new stuff\readme.txt")],
            plan.Operation.Steps.Where(s => s.Action == StepAction.Trash).Select(s => s.Source));
        // Deepest first; "new stuff" is emptied by the sofa's move and the trash.
        Assert.Equal([Mods(@"old\also empty"), Mods(@"old\empty"), Mods("new stuff"), Mods("old")], plan.RemovedFolders);
        Assert.EndsWith(", 2 unneeded files to the trash", plan.Operation.Description, StringComparison.Ordinal);

        world.Apply(plan);
        Assert.False(world.HasFolder(Mods("old")));
        Assert.True(world.HasFile(Mods(@"kept\notes.txt")));
        Assert.True(world.HasFile(Mods(@"mccc\mc_settings.ini")));
        Assert.True(world.HasFile(Mods("Resource.cfg")));

        var again = world.Plan(Tidy);
        Assert.Empty(again.Operation.Steps); // organizing twice changes nothing
    }

    [Fact]
    public void On_ALockedFolder_KeepsItsReadmes_AndStaysEvenWhenEmpty()
    {
        var world = new PlanWorld([Other(@"My CC\readme.txt", FileKind.Junk, Category.Junk)]).WithFolder(@"Mods\My CC\empty");

        var plan = world.Plan(Tidy with { Locks = new LockSet(["my cc"], []) });

        Assert.Empty(plan.Violations);
        Assert.Empty(plan.Trashed);
        Assert.Empty(plan.RemovedFolders);
    }

    [Fact]
    public void TheValidator_OnlyLetsOrganizeTrashUnneededFiles_WhenAsked()
    {
        IReadOnlyList<OrganizeItem> items =
        [
            Package("sofa.package"),
            Other("readme.txt", FileKind.Junk, Category.Junk),
            Other(@"kept\notes.txt", FileKind.Junk, Category.Junk) with { Locked = true },
        ];
        var disk = new PlanWorld(items).Disk;

        Assert.Equal(PlanRule.Delete, Assert.Single(PlanValidator.Validate(items, [new PlannedStep(StepAction.Trash, Mods("readme.txt"))], 5, disk)).Rule);
        Assert.Empty(PlanValidator.Validate(items, [new PlannedStep(StepAction.Trash, Mods("readme.txt"))], 5, disk, allowUnneededTrash: true));
        Assert.Equal(PlanRule.Delete, Assert.Single(
            PlanValidator.Validate(items, [new PlannedStep(StepAction.Trash, Mods("sofa.package"))], 5, disk, allowUnneededTrash: true)).Rule);
        Assert.Equal(PlanRule.Locked, Assert.Single(
            PlanValidator.Validate(items, [new PlannedStep(StepAction.Trash, Mods(@"kept\notes.txt"))], 5, disk, allowUnneededTrash: true)).Rule);
        Assert.Equal(PlanRule.UnknownFile, Assert.Single(
            PlanValidator.Validate(items, [new PlannedStep(StepAction.Trash, @"Tray\readme.txt")], 5, disk, allowUnneededTrash: true)).Rule);
    }

    [Fact]
    public void EmptyFolders_OnDisk_AreTheOnesWithNoFileAtAnyDepth()
    {
        using var temp = new TempDirectory();
        var paths = new GamePaths(temp.Path);
        Directory.CreateDirectory(Path.Combine(paths.Mods, "old", "empty", "deeper"));
        Directory.CreateDirectory(Path.Combine(paths.Mods, "cc", "empty"));
        File.WriteAllText(Path.Combine(paths.Mods, "cc", "hair.package"), "x");
        Directory.CreateDirectory(Path.Combine(paths.Mods, "hidden"));
        File.WriteAllText(Path.Combine(paths.Mods, "hidden", "desktop.ini"), "x");
        File.SetAttributes(Path.Combine(paths.Mods, "hidden", "desktop.ini"), FileAttributes.Hidden);

        var empty = PlanDisk.EmptyFoldersUnder(paths).Order(StringComparer.OrdinalIgnoreCase);

        Assert.Equal([@"Mods\cc\empty", @"Mods\old", @"Mods\old\empty", @"Mods\old\empty\deeper"], empty);
    }

    [Fact]
    public void EmptyFolders_OnDisk_SkipLinkedFolders_AndWhatIsInThem()
    {
        using var temp = new TempDirectory();
        var paths = new GamePaths(temp.Path);
        var elsewhere = Path.Combine(temp.Path, "other drive", "CC");
        Directory.CreateDirectory(Path.Combine(elsewhere, "empty inside"));
        Directory.CreateDirectory(paths.Mods);
        string[] links = [Path.Combine(paths.Mods, "linked"), Path.Combine(paths.Mods, "broken link")];
        MakeJunction(links[0], elsewhere);
        MakeJunction(links[1], Path.Combine(temp.Path, "gone"));
        try
        {
            Assert.Empty(PlanDisk.EmptyFoldersUnder(paths)); // removing a link would lose it: Undo makes a plain folder
        }
        finally
        {
            foreach (var link in links)
            {
                Directory.Delete(link); // the link only (temp test folder); the temp folder's cleanup can't remove a broken one
            }
        }
    }

    [Fact]
    public void TheValidator_RefusesTrashingNextToAScriptMod()
    {
        IReadOnlyList<OrganizeItem> items =
        [
            Script(@"mccc\mc_cmd_center.ts4script"),
            Other(@"mccc\mc_settings.ini", FileKind.Junk, Category.Junk),
        ];

        var violation = Assert.Single(PlanValidator.Validate(
            items, [new PlannedStep(StepAction.Trash, Mods(@"mccc\mc_settings.ini"))], 5, new PlanWorld(items).Disk, allowUnneededTrash: true));

        Assert.Equal(PlanRule.Delete, violation.Rule);
    }

    // A directory junction, as players make with "mklink /J" to keep CC on another drive. Needs no admin rights.
    private static void MakeJunction(string link, string target)
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("cmd didn't start");
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J {link}");
    }
}
