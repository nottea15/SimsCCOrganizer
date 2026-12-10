using SimsModManager.Core.Data;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Problems;
using SimsModManager.Core.Scanning;
using SimsModManager.Core.Tests.Operations;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Problems;

/// <summary>The Problems screen's "Fix all" plans, run through the real journal on a scanned sandbox.</summary>
public sealed class ProblemFixerTests : IDisposable
{
    private readonly JournalFixture _f = new();

    public void Dispose() => _f.Dispose();

    private async Task<IReadOnlyList<IndexedFile>> ScanAsync()
    {
        await _f.RescanAsync();
        return await _f.Files.ListAsync(_f.Library.Id);
    }

    private async Task<FileProblems> ProblemsAsync() =>
        (await _f.Files.ListAsync(_f.Library.Id)).Aggregate(FileProblems.None, (all, f) => all | f.Problems);

    [Fact]
    public async Task ScriptsUp_MovesTheScript_ItsPackage_AndItsSettings_ToTheFirstFolder()
    {
        await _f.Database.InitializeAsync();
        ScriptBuilder.Save(_f.Mods(@"SCRIPTS\old\mc_cmd_center.ts4script"), "mc_cmd");
        await new PackageBuilder().AddTuning().SaveAsync(_f.Mods(@"SCRIPTS\old\mc_cmd_center.package"));
        await File.WriteAllTextAsync(_f.Mods(@"SCRIPTS\old\mc_settings.cfg"), "x=1");
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods(@"SCRIPTS\old\hair.package"));
        var library = await ScanAsync();

        var plan = ProblemFixer.ScriptsUp(_f.Paths, library, _f.Library.MaxPackageDepth);

        Assert.True(plan.IsExecutable, string.Join("; ", plan.Violations.Select(v => v.Message)));
        Assert.Equal("Moved 1 script mod up", plan.Operation.Description);
        Assert.Equal(
            [
                new FixMove(@"Mods\SCRIPTS\old\mc_cmd_center.ts4script", @"Mods\SCRIPTS\mc_cmd_center.ts4script"),
                new FixMove(@"Mods\SCRIPTS\old\mc_cmd_center.package", @"Mods\SCRIPTS\mc_cmd_center.package"),
                new FixMove(@"Mods\SCRIPTS\old\mc_settings.cfg", @"Mods\SCRIPTS\mc_settings.cfg"),
            ],
            plan.Moves);

        var result = await _f.Journal.RunAsync(_f.Library, plan.Operation);

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.True(File.Exists(_f.Mods(@"SCRIPTS\mc_cmd_center.ts4script")));
        Assert.True(File.Exists(_f.Mods(@"SCRIPTS\old\hair.package")), "a package without a script stays");
        Assert.Equal(FileProblems.None, await ProblemsAsync() & FileProblems.ScriptTooDeep);

        await _f.Journal.UndoAsync(_f.Library, result.OperationId);
        Assert.True(File.Exists(_f.Mods(@"SCRIPTS\old\mc_settings.cfg")));
    }

    [Fact]
    public async Task ScriptsUp_LeavesAShippedResourceCfg_AndKeepsAScriptWithItsSettings()
    {
        await _f.Database.InitializeAsync();
        // A mod folder that shipped its own Resource.cfg: the script still moves, the cfg (the game's) never does.
        ScriptBuilder.Save(_f.Mods(@"A\deep\a.ts4script"), "a");
        await File.WriteAllTextAsync(_f.Mods(@"A\deep\Resource.cfg"), "Priority 500");
        // A script whose settings name is already taken up there: the whole group stays, not the script alone.
        ScriptBuilder.Save(_f.Mods(@"B\deep\b.ts4script"), "b");
        await File.WriteAllTextAsync(_f.Mods(@"B\deep\settings.cfg"), "mine=1");
        await File.WriteAllTextAsync(_f.Mods(@"B\settings.cfg"), "someone else's");
        var library = await ScanAsync();

        var plan = ProblemFixer.ScriptsUp(_f.Paths, library, _f.Library.MaxPackageDepth);

        Assert.True(plan.IsExecutable, string.Join("; ", plan.Violations.Select(v => v.Message)));
        Assert.Equal([new FixMove(@"Mods\A\deep\a.ts4script", @"Mods\A\a.ts4script")], plan.Moves);
    }

    [Fact]
    public async Task ScriptsUp_RenamesAPairTogether_WhenTheNameIsTaken()
    {
        await _f.Database.InitializeAsync();
        ScriptBuilder.Save(_f.Mods(@"S\x.ts4script"), "x_old");
        ScriptBuilder.Save(_f.Mods(@"S\deep\x.ts4script"), "x_new");
        await new PackageBuilder().AddTuning().SaveAsync(_f.Mods(@"S\deep\x.package"));
        var library = await ScanAsync();

        var plan = ProblemFixer.ScriptsUp(_f.Paths, library, _f.Library.MaxPackageDepth);

        Assert.True(plan.IsExecutable);
        Assert.Equal([@"Mods\S\x (2).ts4script", @"Mods\S\x (2).package"], plan.Moves.Select(m => m.To));
    }

    [Fact]
    public async Task PackagesUp_WithAnUnknownDepth_UsesTheGamesDefault_NotTheModsRoot()
    {
        await _f.Database.InitializeAsync();
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods(@"a\b\c\d\e\f\g\deep.package"));
        var library = await ScanAsync();

        var plan = ProblemFixer.PackagesUp(_f.Paths, library, maxPackageDepth: -1);

        Assert.Equal([new FixMove(@"Mods\a\b\c\d\e\f\g\deep.package", @"Mods\a\b\c\d\e\deep.package")], plan.Moves);
    }

    [Fact]
    public async Task PackagesUp_MovesToTheDeepestFolderTheGameLoads()
    {
        await _f.Database.InitializeAsync();
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods(@"a\b\c\d\e\f\g\deep.package"));
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods(@"a\fine.package"));
        var library = await ScanAsync();

        var plan = ProblemFixer.PackagesUp(_f.Paths, library, _f.Library.MaxPackageDepth);

        Assert.True(plan.IsExecutable);
        Assert.Equal(new FixMove(@"Mods\a\b\c\d\e\f\g\deep.package", @"Mods\a\b\c\d\e\deep.package"), Assert.Single(plan.Moves));
        await _f.Journal.RunAsync(_f.Library, plan.Operation);
        Assert.Equal(FileProblems.None, await ProblemsAsync());
    }

    [Fact]
    public async Task TrayFiles_GoToTray_CreatingIt_AndATakenNameStays()
    {
        await _f.Database.InitializeAsync();
        Directory.CreateDirectory(_f.Mods("Lots"));
        await File.WriteAllTextAsync(_f.Mods(@"Lots\0x00F2!0x0812.trayitem"), "tray");
        await File.WriteAllTextAsync(_f.Mods(@"Lots\0x00F2!0x0812.blueprint"), "tray");
        var library = await ScanAsync();
        var plan = ProblemFixer.TrayFiles(_f.Paths, library, _f.Library.MaxPackageDepth);

        Assert.True(plan.IsExecutable, string.Join("; ", plan.Violations.Select(v => v.Message)));
        Assert.Equal("Moved 2 tray files to Tray", plan.Operation.Description);
        Assert.Equal(new PlannedStep(StepAction.CreateDirectory, "Tray"), plan.Operation.Steps[0]);
        await _f.Journal.RunAsync(_f.Library, plan.Operation);
        Assert.True(File.Exists(Path.Combine(_f.Paths.Tray, "0x00F2!0x0812.trayitem")));

        await File.WriteAllTextAsync(_f.Mods(@"Lots\0x00F2!0x0812.trayitem"), "again");
        var again = ProblemFixer.TrayFiles(_f.Paths, await ScanAsync(), _f.Library.MaxPackageDepth);
        Assert.Empty(again.Moves);
        Assert.False(again.IsExecutable);
    }

    [Fact]
    public async Task TrashDamaged_TakesCorruptAndEmptyPackages_NeverUnreadableOnes()
    {
        await _f.Database.InitializeAsync();
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods("fine.package"));
        await File.WriteAllTextAsync(_f.Mods("broken.package"), "not a package");
        await File.WriteAllBytesAsync(_f.Mods("empty.package"), []);
        var library = await ScanAsync();
        var locked = library[0] with { Id = 999, RelativePath = "locked.package", Problems = FileProblems.Unreadable | FileProblems.Corrupt };

        var plan = ProblemFixer.TrashDamaged([.. library, locked]);

        Assert.Equal([@"Mods\broken.package", @"Mods\empty.package"], plan.Steps.Select(s => s.Source));
        Assert.Equal("Moved 2 damaged files to the trash", plan.Description);
        Assert.Equal(OperationStatus.Done, (await _f.Journal.RunAsync(_f.Library, plan)).Status);
    }
}
