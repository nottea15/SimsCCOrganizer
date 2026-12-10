using SimsModManager.App.ViewModels;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>
/// The Problems page through the shell, on a scanned sandbox with a script mod too deep (and its package), a damaged
/// package and two packages that share an object.
/// </summary>
public sealed class ProblemsShellTests
{
    private const string DeepScript = @"SCRIPTS\old\mc_cmd_center.ts4script";
    private const string DeepScriptPackage = @"SCRIPTS\old\mc_cmd_center.package";
    private const string Broken = @"BB\lamp_v2.package";

    [Fact]
    public async Task TheSidebarRow_OpensThePage_WithOneCardPerKind()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);

        var row = shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Problems);
        Assert.Equal(4, row.Count); // the script, the broken lamp, the two neon sets
        row.SelectCommand.Execute(null);

        Assert.True(shell.ShowProblems);
        Assert.False(shell.ShowDetails);
        Assert.Equal(
            [ProblemCardKind.ScriptsTooDeep, ProblemCardKind.Damaged, ProblemCardKind.Conflicts, ProblemCardKind.Duplicates],
            shell.Problems.Cards.Select(c => c.Kind));
        var scripts = shell.Problems.Cards[0];
        Assert.Equal(new ProblemExample(DeepScript, @"SCRIPTS\"), Assert.Single(scripts.Examples));
        Assert.StartsWith("3 kinds · 2 files", shell.Problems.SummaryText, StringComparison.Ordinal);
        Assert.Equal("Move it to the trash", shell.Problems.Cards[1].PrimaryText);

        shell.Problems.Cards[^1].PrimaryCommand.Execute(null); // "Open Duplicates →"
        Assert.True(shell.ShowDuplicates);
    }

    [Fact]
    public async Task FixAll_AsksFirst_MovesTheScriptWithItsPackage_ThenUndoPutsThemBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var card = shell.Problems.Cards.Single(c => c.Kind == ProblemCardKind.ScriptsTooDeep);

        card.PrimaryCommand.Execute(null);
        Assert.True(card.IsConfirming);
        Assert.Equal("Move 1 script mod up?", card.ConfirmTitle);
        Assert.Equal("Move 2 files", card.ConfirmButtonText);
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, @"SCRIPTS\mc_cmd_center.ts4script")), "nothing moves before Confirm");

        card.ConfirmCommand.Execute(null);
        await shell.LastOperation;

        Assert.Null(shell.Problem);
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"SCRIPTS\mc_cmd_center.ts4script")));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"SCRIPTS\mc_cmd_center.package")));
        Assert.DoesNotContain(shell.Problems.Cards, c => c.Kind == ProblemCardKind.ScriptsTooDeep);
        Assert.Equal("Moved 1 script mod up · Undo puts them back", shell.Problems.NoticeText);

        shell.Problems.UndoNoticeCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, DeepScript)));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, DeepScriptPackage)));
        Assert.False(shell.Problems.HasNotice);
        Assert.Contains(shell.Problems.Cards, c => c.Kind == ProblemCardKind.ScriptsTooDeep);
    }

    [Fact]
    public async Task Damaged_GoesToTheTrash_InOneBatch()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);

        shell.Problems.Cards.Single(c => c.Kind == ProblemCardKind.Damaged).PrimaryCommand.Execute(null);
        await shell.LastOperation;

        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, Broken)));
        Assert.DoesNotContain(shell.Problems.Cards, c => c.Kind == ProblemCardKind.Damaged);
        Assert.Equal("Moved 1 damaged file to the trash · Undo puts them back", shell.Problems.NoticeText);
    }

    [Fact]
    public async Task NotAProblem_HidesTheConflict_AndUndoBringsItBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var conflicts = shell.Problems.Cards.Single(c => c.Kind == ProblemCardKind.Conflicts);
        var row = Assert.Single(conflicts.Conflicts);
        Assert.Equal("neon_set01 ↔ neon_set02", row.FilesText);
        Assert.Equal("4 shared resources · catalog entry, object definition, object tuning · same creator", row.DetailText);

        row.DismissCommand.Execute(null);
        await shell.LastOperation;

        Assert.DoesNotContain(shell.Problems.Cards, c => c.Kind == ProblemCardKind.Conflicts);
        Assert.Equal(2, shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Problems).Count);
        Assert.Equal("“neon_set01 ↔ neon_set02” marked as not a problem", shell.Problems.NoticeText);

        shell.Problems.UndoNoticeCommand.Execute(null);
        await shell.LastOperation;
        Assert.Contains(shell.Problems.Cards, c => c.Kind == ProblemCardKind.Conflicts);
    }

    [Fact]
    public async Task DisableOne_DisablesThatFile_AndTheConflictGoes()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var row = shell.Problems.Cards.Single(c => c.Kind == ProblemCardKind.Conflicts).Conflicts[0];

        row.DisableOptions[1].DisableCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Root, "Mods_Disabled", "neon_set02.package")));
        Assert.DoesNotContain(shell.Problems.Cards, c => c.Kind == ProblemCardKind.Conflicts);
    }

    /// <summary>The shell sandbox plus this page's problems.</summary>
    internal static async Task AddProblemsAsync(ShellHarness harness)
    {
        var mods = harness.Game.Mods;
        Directory.CreateDirectory(Path.Combine(mods, @"SCRIPTS\old"));
        ScriptBuilder.Save(Path.Combine(mods, DeepScript), "mc_cmd");
        await new PackageBuilder().AddTuning().SaveAsync(Path.Combine(mods, DeepScriptPackage));
        await File.WriteAllTextAsync(Path.Combine(mods, Broken), "cut off");
        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(shared).SaveAsync(Path.Combine(mods, "neon_set01.package"));
        await new PackageBuilder().AddObject(shared).AddClip().SaveAsync(Path.Combine(mods, "neon_set02.package"));
    }

    private static async Task<MainWindowViewModel> StartAsync(ShellHarness harness)
    {
        await harness.CreateSandboxAsync();
        await AddProblemsAsync(harness);
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        shell.Sidebar.Open(LibraryScope.Problems);
        return shell;
    }
}
