using SimsModManager.App.ViewModels;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>
/// The redesigned creator review (variant A of the creator-review canvas): every file of a creator listed inline,
/// "Move to Unknown", moving a whole unknown group to a creator that already exists (with or without a rule),
/// the picker's sections, the wide Unknown panel and the notice when a creator loses its last file.
/// The shell's sandbox has simsTrouble (two files in CAS\) and two loose unknown files.
/// </summary>
public sealed class CreatorReviewRedesignTests
{
    [Fact]
    public async Task AnOpenCreator_ListsEveryFile_InTheTable()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        const int Count = 260; // more than the old 200-file cap
        for (var i = 0; i < Count; i++)
        {
            await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, "Big", $"[BigCC] Item{i:000}.package"));
        }

        var review = await OpenReviewAsync(harness, sandbox: false);
        var row = review.Rows.Single(r => r.Name == "BigCC");
        row.ToggleFilesCommand.Execute(null);

        Assert.Equal(Count, row.VisibleFiles.Count);
        var at = review.Lines.IndexOf(row);
        Assert.IsType<CreatorFilesHeader>(review.Lines[at + 1]);
        Assert.Equal(Count, review.Lines.Skip(at + 2).TakeWhile(l => l is CreatorFileViewModel).Count());

        row.ToggleFilesCommand.Execute(null);
        Assert.DoesNotContain(review.Lines, l => l is CreatorFileViewModel);
    }

    [Fact]
    public async Task AFile_CanBeMovedToUnknown_AndUndoGivesItBack()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        var row = Assert.Single(review.Rows);
        row.ToggleFilesCommand.Execute(null);
        var file = row.VisibleFiles[0];
        Assert.True(file.CanMoveToUnknown);

        await file.MoveToUnknownCommand.ExecuteAsync(null);

        Assert.Equal("1", Assert.Single(review.Rows).FilesText);
        Assert.Contains(review.LooseFiles, f => f.FileName == "simsTrouble_Top.package");
        Assert.Equal("Moved 1 file to Unknown.", review.Notice);

        await review.UndoCommand.ExecuteAsync(null);

        Assert.Equal("2", Assert.Single(review.Rows).FilesText);
        Assert.DoesNotContain(review.LooseFiles, f => f.FileName == "simsTrouble_Top.package");
    }

    [Fact]
    public async Task AFileSentToUnknown_SaysSetByYou_AndResetHandsItBackToTheDetector()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        review.Rows[0].ToggleFilesCommand.Execute(null);
        await review.Rows[0].VisibleFiles[0].MoveToUnknownCommand.ExecuteAsync(null);
        var loose = review.LooseFiles.Single(f => f.FileName == "simsTrouble_Top.package");
        Assert.True(loose.IsSetByYou);
        Assert.False(review.LooseFiles.Single(f => f.FileName == "sofa.package").IsSetByYou);

        await loose.ResetCommand.ExecuteAsync(null);

        Assert.Equal("2", Assert.Single(review.Rows).FilesText);
    }

    [Fact]
    public async Task FilesTickedInTheUnknownPanel_StayOutOfTheTablesBar_AndItsMoveToUnknown()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        review.Rows[0].ToggleFilesCommand.Execute(null);
        review.Rows[0].VisibleFiles[0].IsSelected = true;
        review.ShowLooseFilesCommand.Execute(null);
        review.LooseFiles.Single(f => f.FileName == "sofa.package").IsSelected = true;

        Assert.Equal("1 file ticked", review.SelectionText);

        await review.MoveSelectedToUnknownCommand.ExecuteAsync(null);

        Assert.Equal("Moved 1 file to Unknown.", review.Notice);
        Assert.False(review.LooseFiles.Single(f => f.FileName == "sofa.package").IsSetByYou); // still the detector's
    }

    [Fact]
    public async Task ThePanelsOwnMoveTo_TakesOnlyTheFilesTickedInThePanel()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        review.Rows[0].ToggleFilesCommand.Execute(null);
        review.Rows[0].VisibleFiles[0].IsSelected = true;
        review.ShowLooseFilesCommand.Execute(null);
        review.LooseFiles.Single(f => f.FileName == "sofa.package").IsSelected = true;
        Assert.Equal((1, "1 ticked"), (review.SelectedCount, review.LooseSelectionText)); // each bar counts its own side

        review.MoveSelectedLooseCommand.Execute(null);

        Assert.Equal("Move sofa.package to", review.Picker?.Title);
    }

    [Fact]
    public async Task ACreatorThatLosesItsLastFile_LeavesTheList_AndTheNoticeSaysSo()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        var row = Assert.Single(review.Rows);
        row.ToggleFilesCommand.Execute(null);
        row.VisibleFiles[0].IsSelected = true;
        row.VisibleFiles[1].IsSelected = true;

        await review.MoveSelectedToUnknownCommand.ExecuteAsync(null);

        Assert.Empty(review.Rows);
        Assert.Equal("Moved 2 files to Unknown. simsTrouble has no files left, so it left the list.", review.Notice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUnknownGroup_CanJoinACreatorThatExists_AndUndoSplitsItAgain(bool makeRule)
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Peacemaker\[Peacemaker] Sofa.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"iStudy\CreativeBook.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"iStudy\Desk.package"));
        var review = await OpenReviewAsync(harness, sandbox: false);
        var cluster = Assert.Single(review.Clusters, c => c.Label == "folder “iStudy”");

        cluster.MoveToCommand.Execute(null);
        var picker = Assert.IsType<CreatorPickerViewModel>(review.Picker);
        Assert.True(picker.HasRule);
        picker.MakeRule = makeRule;
        picker.SearchText = "Peace";
        await Assert.Single(picker.Matches, m => m.Name == "Peacemaker").ChooseCommand.ExecuteAsync(null);

        Assert.Null(review.Picker);
        Assert.Equal("3", review.Rows.Single(r => r.Name == "Peacemaker").FilesText);
        Assert.DoesNotContain(review.Clusters, c => c.Label == "folder “iStudy”");
        // Without a rule each file is assigned on its own (a FileName rule); with one, the folder itself is claimed.
        var rules = (await harness.Creators.GetRuleSetAsync()).Rules.Where(r => r.Creator == "Peacemaker").ToList();
        Assert.Equal(makeRule, rules.Any(r => r.Kind == Core.Creators.CreatorRuleKind.Folder));
        Assert.Equal(!makeRule, rules.Any(r => r.Kind == Core.Creators.CreatorRuleKind.FileName));

        await review.UndoCommand.ExecuteAsync(null);

        Assert.Equal("1", review.Rows.Single(r => r.Name == "Peacemaker").FilesText);
        Assert.Contains(review.Clusters, c => c.Label == "folder “iStudy”");
        Assert.DoesNotContain((await harness.Creators.GetRuleSetAsync()).Rules, r => r.Creator == "Peacemaker");
    }

    [Fact]
    public async Task ThePicker_OffersACreatorFromTheSameFolder()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Peacemaker\[Peacemaker] Sofa.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Peacemaker\Rug.package"));
        var review = await OpenReviewAsync(harness, sandbox: false);
        review.ShowLooseFilesCommand.Execute(null);
        var rug = review.LooseFiles.Single(f => f.FileName == "Rug.package");
        Assert.False(rug.CanMoveToUnknown); // it has no creator yet

        rug.MoveToCommand.Execute(null);

        var picker = Assert.IsType<CreatorPickerViewModel>(review.Picker);
        Assert.Contains("Peacemaker", picker.Suggested.Concat(picker.Nearby).Select(m => m.Name));
        Assert.False(picker.ShowUnknown);
    }

    [Fact]
    public async Task WideningTheUnknownPanel_MakesTheCreatorRowsCompact()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        Assert.All(review.Rows, r => Assert.True(r.ShowDetails));

        review.ToggleUnknownWideCommand.Execute(null);

        Assert.True(review.IsUnknownWide);
        Assert.All(review.Rows, r => Assert.True(r.IsCompact));

        review.ToggleUnknownWideCommand.Execute(null);
        Assert.All(review.Rows, r => Assert.False(r.IsCompact));
    }

    [Fact]
    public async Task TickSure_CountsOnlyUnconfirmedSureCreators()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Peacemaker\[Peacemaker] Sofa.package"));
        var review = await OpenReviewAsync(harness, sandbox: false);
        Assert.Equal("Tick ≥ 85% (1)", review.TickSureText);

        review.TickSureCommand.Execute(null);

        Assert.Equal(["Peacemaker"], review.Rows.Where(r => r.IsChecked).Select(r => r.Name));
        await review.ConfirmCheckedCommand.ExecuteAsync(null);
        Assert.Equal("Tick ≥ 85% (0)", review.TickSureText);
    }

    private static async Task<CreatorReviewViewModel> OpenReviewAsync(ShellHarness harness, bool sandbox = true)
    {
        if (sandbox)
        {
            await harness.CreateSandboxAsync();
        }

        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        await shell.OrganizeCommand.ExecuteAsync(null);
        return Assert.IsType<OrganizeWizardViewModel>(shell.Overlay).Review;
    }
}
