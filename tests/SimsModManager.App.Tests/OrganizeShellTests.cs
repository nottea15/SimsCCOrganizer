using SimsModManager.App.ViewModels;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>The Organize wizard's creator review through the shell, on a real scanned sandbox and a real DB.</summary>
public sealed class OrganizeShellTests
{
    [Fact]
    public async Task Review_ListsCreatorsAndUnknownFiles()
    {
        using var harness = new ShellHarness();
        var (shell, wizard) = await OpenAsync(harness);
        var review = wizard.Review;

        var row = Assert.Single(review.Rows);
        Assert.Equal(("simsTrouble", "2", "60%"), (row.Name, row.FilesText, row.PercentText));
        Assert.Equal("prefix simsTrouble_", row.Basis);
        Assert.False(row.IsConfirmed);
        Assert.Equal(["sofa.package", "top copy.package"], review.LooseFiles.Select(f => f.FileName));
        Assert.Equal("Unknown creator – 2 files", review.UnknownTitle);
        Assert.Equal("0 confirmed · 1 pending · 2 unknown → _Unknown Creator", review.FooterText);
        Assert.Equal("To review 1", review.NeedsReviewText);
        Assert.False(shell.OrganizeCommand.CanExecute(null)); // one overlay at a time
    }

    [Fact]
    public async Task Confirm_IsSaved_AndTheLibraryDetectsAgainOnClose()
    {
        using var harness = new ShellHarness();
        var (shell, wizard) = await OpenAsync(harness);

        await wizard.Review.Rows[0].ToggleConfirmCommand.ExecuteAsync(null);

        var row = wizard.Review.Rows[0];
        Assert.True(row.IsConfirmed);
        Assert.Equal("✓ Confirmed", row.ConfirmText);
        Assert.Equal(["simsTrouble"], (await harness.Creators.GetRuleSetAsync()).KnownCreators);

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;

        Assert.Null(shell.Overlay);
        var hair = Items(shell).Single(i => i.FileName == "simsTrouble_WavyBob_Hair.package");
        Assert.Equal(80, hair.Creator?.Percent); // a confirmed creator's name: 1 − 0.4 × 0.5
    }

    [Fact]
    public async Task Rename_RenamesTheCreator_InTheLibraryToo()
    {
        using var harness = new ShellHarness();
        var (shell, wizard) = await OpenAsync(harness);
        var row = wizard.Review.Rows[0];

        row.StartRenameCommand.Execute(null);
        row.RenameText = "SimsTrouble Studio";
        await row.CommitRenameCommand.ExecuteAsync(null);

        Assert.Equal("SimsTrouble Studio", Assert.Single(wizard.Review.Rows).Name);
        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        Assert.All(Items(shell).Where(i => i.FileName.StartsWith("simsTrouble", StringComparison.Ordinal)),
            i => Assert.Equal("SimsTrouble Studio", i.Creator?.Name));
    }

    [Fact]
    public async Task AFolderSuggestion_CanBeAssigned()
    {
        using var harness = new ShellHarness();
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"iStudy\CreativeBook.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"iStudy\Desk.package"));
        var (_, wizard) = await OpenAsync(harness);

        var cluster = Assert.Single(wizard.Review.Clusters);
        Assert.Equal(("folder “iStudy”", "Move to iStudy"), (cluster.Label, cluster.MoveToSuggestionText));
        Assert.StartsWith("2 files", cluster.CountText, StringComparison.Ordinal);

        await cluster.MoveToSuggestionCommand.ExecuteAsync(null);

        Assert.Contains(wizard.Review.Rows, r => r.Name == "iStudy" && r.FilesText == "2" && r.IsConfirmed);
        Assert.Empty(wizard.Review.Clusters);
    }

    [Fact]
    public async Task AShortPrefix_CanBecomeARule()
    {
        using var harness = new ShellHarness();
        foreach (var name in new[] { "PC-TS4-Armchair", "PC-TS4-Pendant", "PC-TS4-Lamp" })
        {
            await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, name + ".package"));
        }

        var (_, wizard) = await OpenAsync(harness);
        var cluster = Assert.Single(wizard.Review.Clusters);
        Assert.Equal("PC-*", cluster.Label);
        Assert.True(cluster.CanMakeRule);

        cluster.MoveToCommand.Execute(null);
        var picker = Assert.IsType<CreatorPickerViewModel>(wizard.Review.Picker);
        Assert.True(picker.MakeRule); // a group is moved by a rule unless the user turns it off
        picker.SearchText = "PeachCottage";
        await picker.CreateCommand.ExecuteAsync(null);

        var row = Assert.Single(wizard.Review.Rows, r => r.Name == "PeachCottage");
        Assert.Equal(("3", "100%"), (row.FilesText, row.PercentText));
        Assert.Equal("your rule: file names starting with “PC-”", row.Basis);
    }

    [Fact]
    public async Task TickSure_TicksOnlySureCreators_AndConfirmTakesThem()
    {
        using var harness = new ShellHarness();
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Peacemaker\[Peacemaker] Sofa.package"));
        var (_, wizard) = await OpenAsync(harness);

        wizard.Review.TickSureCommand.Execute(null);
        await wizard.Review.ConfirmCheckedCommand.ExecuteAsync(null);

        Assert.True(wizard.Review.Rows.Single(r => r.Name == "Peacemaker").IsConfirmed);   // 1 − 0.25 × 0.55 = 86%
        Assert.False(wizard.Review.Rows.Single(r => r.Name == "simsTrouble").IsConfirmed); // 60%
    }

    private static IEnumerable<LibraryItem> Items(MainWindowViewModel shell) => shell.Library.Groups.SelectMany(g => g.Items);

    private static async Task<(MainWindowViewModel Shell, OrganizeWizardViewModel Wizard)> OpenAsync(ShellHarness harness)
    {
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        await shell.OrganizeCommand.ExecuteAsync(null);
        return (shell, Assert.IsType<OrganizeWizardViewModel>(shell.Overlay));
    }
}
