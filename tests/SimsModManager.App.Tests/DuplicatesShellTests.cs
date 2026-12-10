using SimsModManager.App.ViewModels;
using SimsModManager.Core.Duplicates;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>
/// The Duplicates page through the shell, on a real scanned sandbox: the sandbox's top has an exact copy
/// ("top copy.package"), and a test can add two versions of one cardigan.
/// </summary>
public sealed class DuplicatesShellTests
{
    private const string Top = @"CAS\simsTrouble_Top.package";
    private const string TopCopy = "top copy.package";
    private const string OldCardigan = @"CAS\luxe_Cardigan.package";
    private const string NewCardigan = @"CAS\luxe_Cardigan_v2.package";

    [Fact]
    public async Task TheSidebarRow_OpensThePage_WithTheCopyToTrashMarked()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);

        var row = shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Duplicates);
        Assert.Equal(1, row.Count); // groups, not files
        row.SelectCommand.Execute(null);

        Assert.True(shell.ShowDuplicates);
        Assert.False(shell.ShowDetails);
        Assert.Equal(2, shell.MainColumnSpan);
        var group = Assert.Single(shell.Duplicates.ExactGroups);
        Assert.Empty(shell.Duplicates.VersionGroups);
        Assert.Equal(Top, group.Kept?.File.RelativePath);
        Assert.Equal("original name", group.Kept?.WhyText);
        var copy = group.Cards.Single(c => c.File.RelativePath == TopCopy);
        Assert.Equal(("→ TRASH", "Keep this one instead"), (copy.BadgeText, copy.ActionText));
        Assert.Equal("Trash 1 extra copy", shell.Duplicates.TrashText);
        Assert.StartsWith("1 group · 2 files · ", shell.Duplicates.SummaryText, StringComparison.Ordinal);

        shell.Sidebar.Top[0].SelectCommand.Execute(null);
        Assert.True(shell.ShowLibrary);
        Assert.True(shell.ShowDetails);
    }

    [Fact]
    public async Task Trash_MovesTheExtraCopy_ThenTheNoticesUndo_PutsItBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);

        shell.Duplicates.TrashCommand.Execute(null);
        await shell.LastOperation;

        Assert.Null(shell.Problem);
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, TopCopy)));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Top)));
        Assert.True(shell.Duplicates.IsEmpty);
        Assert.Equal("Trashed 1 extra copy of simsTrouble_Top · they're in the app trash, not deleted", shell.Duplicates.NoticeText);

        shell.Duplicates.UndoNoticeCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, TopCopy)));
        Assert.False(shell.Duplicates.HasNotice);
        Assert.Single(shell.Duplicates.ExactGroups);
    }

    [Fact]
    public async Task KeepRule_AndKeepAll_ChangeWhatGoes()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        File.SetLastWriteTimeUtc(Path.Combine(harness.Game.Mods, TopCopy), DateTime.UtcNow.AddDays(1));
        var shell = await StartScannedAsync(harness);
        var group = Assert.Single(shell.Duplicates.ExactGroups);

        shell.Duplicates.SetKeepRuleCommand.Execute(KeepRule.Newest);
        Assert.Equal(TopCopy, group.Kept?.File.RelativePath);
        Assert.Equal("Newest", shell.Duplicates.KeepRuleText);

        group.ToggleKeepAllCommand.Execute(null);
        Assert.All(group.Cards, c => Assert.True(c.IsKeep));
        Assert.Equal(0, shell.Duplicates.TrashCount);
        Assert.False(shell.Duplicates.TrashCommand.CanExecute(null));
        Assert.Equal("Remove extras", group.ExactLinkText);

        // Picking a card by hand overrides both the rule and "keep both".
        group.Cards.Single(c => c.File.RelativePath == Top).KeepCommand.Execute(null);
        Assert.Equal((Top, "picked by you"), (group.Kept?.File.RelativePath, group.Kept?.WhyText));
        Assert.Equal(1, shell.Duplicates.TrashCount);
    }

    [Fact]
    public async Task OtherVersions_StayUndecided_UntilKeepNewestOrAPick()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var cardigan = PackageBuilder.NextInstance();
        await new PackageBuilder().Add(0x0BADF00D, 0, cardigan, [1]).SaveAsync(Path.Combine(harness.Game.Mods, OldCardigan));
        await new PackageBuilder().Add(0x0BADF00D, 0, cardigan, [2]).SaveAsync(Path.Combine(harness.Game.Mods, NewCardigan));
        File.SetLastWriteTimeUtc(Path.Combine(harness.Game.Mods, OldCardigan), DateTime.UtcNow.AddDays(-30));
        var shell = await StartScannedAsync(harness);

        Assert.Equal(2, shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Duplicates).Count);
        var versions = Assert.Single(shell.Duplicates.VersionGroups);
        Assert.All(versions.Cards, c => Assert.Equal("UNDECIDED", c.BadgeText));
        Assert.True(versions.Cards.Single(c => c.File.RelativePath == NewCardigan).IsNewer);
        Assert.Equal(1, shell.Duplicates.TrashCount); // only the exact copy so far

        versions.KeepNewestCommand.Execute(null);
        Assert.Equal((NewCardigan, "newest"), (versions.Kept?.File.RelativePath, versions.Kept?.WhyText));
        Assert.True(versions.IsDecided);
        Assert.Equal(2, shell.Duplicates.TrashCount);

        versions.UndecideCommand.Execute(null);
        Assert.Null(versions.Kept);
        Assert.Equal(1, shell.Duplicates.TrashCount);

        versions.Cards.Single(c => c.File.RelativePath == OldCardigan).KeepCommand.Execute(null);
        shell.Duplicates.TrashCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, OldCardigan)));
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, NewCardigan)));
        Assert.Equal("Trashed 2 extra copies · they're in the app trash, not deleted", shell.Duplicates.NoticeText);
    }

    private static async Task<MainWindowViewModel> StartAsync(ShellHarness harness)
    {
        await harness.CreateSandboxAsync();
        return await StartScannedAsync(harness);
    }

    private static async Task<MainWindowViewModel> StartScannedAsync(ShellHarness harness)
    {
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        return shell;
    }
}
