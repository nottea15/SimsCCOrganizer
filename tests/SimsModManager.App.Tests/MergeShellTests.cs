using SimsModManager.App.ViewModels;
using SimsModManager.Core.Merging;

namespace SimsModManager.App.Tests;

/// <summary>
/// Merge and unmerge through the shell, on the scanned sandbox: the wavy bob and the sofa can merge; the top and
/// its exact copy share every resource, so the dialog leaves them out unless told otherwise.
/// </summary>
public sealed class MergeShellTests
{
    private const string Bob = @"CAS\simsTrouble_WavyBob_Hair.package";
    private const string Sofa = @"BB\sofa.package";

    [Fact]
    public async Task TheDialog_ChecksTheSelection_ThenMerging_OpensTheMergedPage()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);

        var dialog = await OpenDialogAsync(shell);

        Assert.Equal("CC_merged", dialog.Name);
        Assert.Equal(@"Mods\CC_merged.package", dialog.TargetPath);
        var check = Assert.IsType<MergeCheck>(dialog.Check);
        Assert.Equal([Sofa, Bob], check.Included.Select(f => f.RelativePath).Order(StringComparer.Ordinal));
        Assert.True(dialog.HasCollisions);
        Assert.Equal("2 files share a resource", dialog.CollisionLine?.Bold);
        Assert.StartsWith("2 packages · ", dialog.Lines[0].Bold, StringComparison.Ordinal);
        Assert.Equal("Merge 2 files", dialog.MergeText);

        dialog.Name = "bad:name";
        Assert.False(dialog.MergeCommand.CanExecute(null));
        dialog.Name = "my_merge";

        await dialog.MergeCommand.ExecuteAsync(null);

        Assert.Null(shell.Problem);
        Assert.Null(shell.Overlay);
        Assert.True(shell.ShowMerged);
        var row = Assert.Single(shell.Merged.Rows);
        Assert.Equal("my_merge.package", row.Name);
        Assert.StartsWith("2 files", row.FromText, StringComparison.Ordinal);
        Assert.Equal("✓ archive checked", row.StateText);
        Assert.Equal(1, shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Merged).Count);
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, Bob)));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, "my_merge.package")));

        shell.Sidebar.Top[0].SelectCommand.Execute(null);
        var card = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.IsMerged);
        Assert.Equal("MERGED · 2", card.MergedText);
    }

    [Fact]
    public async Task NewerWins_TakesTheTopAndItsCopy_In()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var dialog = await OpenDialogAsync(shell);

        await dialog.SetPolicyCommand.ExecuteAsync(CollisionPolicy.NewerWins);

        Assert.True(dialog.IsNewerWins);
        Assert.Equal(4, dialog.Check?.Included.Count);
        Assert.Equal("Merge 4 files", dialog.MergeText);
    }

    [Fact]
    public async Task Unmerge_AsksFirst_PutsTheFilesBack_AndUndoMergesAgain()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var dialog = await OpenDialogAsync(shell);
        await dialog.MergeCommand.ExecuteAsync(null);
        var row = Assert.Single(shell.Merged.Rows);

        row.AskUnmergeCommand.Execute(null);
        Assert.True(row.IsConfirming);
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, "CC_merged.package")), "nothing happens before the confirm");
        row.UnmergeCommand.Execute(null);
        await shell.LastOperation;

        Assert.Null(shell.Problem);
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Bob)));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Sofa)));
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, "CC_merged.package")));
        Assert.True(shell.Merged.IsEmpty);
        Assert.Equal("Unmerged CC_merged.package into 2 packages · Undo merges them again", shell.Merged.NoticeText);

        shell.Merged.UndoNoticeCommand.Execute(null);
        await shell.LastOperation;

        Assert.Single(shell.Merged.Rows);
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, Bob)));
    }

    [Fact]
    public async Task AMergedPackage_KeepsTheCategory_AllItsOriginalsHad()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        shell.Library.SelectAllCommand.Execute(null);
        shell.Library.MoveToCategoryCommand.Execute(null);
        shell.Library.CategoryPicker!.SearchText = "Holiday";
        await shell.Library.CategoryPicker.SubmitCommand.ExecuteAsync(null);
        await shell.LastOperation;

        var dialog = await OpenDialogAsync(shell);
        await dialog.MergeCommand.ExecuteAsync(null);
        await shell.LastOperation;

        var made = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.IsMerged).Item;
        Assert.Equal("Holiday", made.Tag);
        Assert.True((await harness.Categories.AssignmentsAsync(shell.CurrentLibrary!.Id)).ContainsKey(made.Id));
    }

    private static async Task<MergeDialogViewModel> OpenDialogAsync(MainWindowViewModel shell)
    {
        shell.Library.SelectAllCommand.Execute(null);
        Assert.True(shell.Library.MergeCommand.CanExecute(null));
        shell.Library.MergeCommand.Execute(null);
        await shell.LastOperation;
        return Assert.IsType<MergeDialogViewModel>(shell.Overlay);
    }

    private static async Task<MainWindowViewModel> StartAsync(ShellHarness harness)
    {
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        return shell;
    }
}
