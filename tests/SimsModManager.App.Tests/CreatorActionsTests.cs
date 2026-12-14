using Microsoft.Extensions.Logging.Abstractions;
using SimsModManager.App.ViewModels;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>
/// The creator review's row actions (design/creator-actions.html): "Not a creator", a creator's files, "Move to…"
/// with a new creator, Merge into through the picker, and Undo. On the shell's scanned sandbox: simsTrouble has
/// two files in CAS\, and sofa.package and "top copy.package" are loose unknown files.
/// </summary>
public sealed class CreatorActionsTests
{
    [Fact]
    public async Task NotACreator_SendsItsFilesToUnknown_AndUndoBringsItBack()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        var row = Assert.Single(review.Rows);
        Assert.True(row.CanIgnore);

        await row.NotACreatorCommand.ExecuteAsync(null);

        Assert.Empty(review.Rows);
        Assert.Equal(4, review.LooseFiles.Count);
        Assert.Equal("“simsTrouble” is no longer treated as a creator. Its 2 files are now unknown.", review.Notice);
        Assert.Equal(["simsTrouble"], review.IgnoredNames.Select(n => n.Name));
        Assert.Equal(["simsTrouble"], (await harness.Creators.GetRuleSetAsync()).NotCreators);

        await review.UndoCommand.ExecuteAsync(null);

        Assert.Equal("simsTrouble", Assert.Single(review.Rows).Name);
        Assert.Empty(review.IgnoredNames);
        Assert.Null(review.Notice);
    }

    [Fact]
    public async Task AnIgnoredName_CanBeRestoredFromItsChip()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        await review.Rows[0].NotACreatorCommand.ExecuteAsync(null);

        await Assert.Single(review.IgnoredNames).RestoreCommand.ExecuteAsync(null);

        Assert.Single(review.Rows);
        Assert.False(review.HasIgnoredNames);
    }

    [Fact]
    public async Task ACorrection_KeepsTheRows_SoTheTableKeepsItsControls()
    {
        using var harness = new ShellHarness();
        await AddTwoCreatorsAsync(harness);
        var (_, wizard) = await OpenAsync(harness);
        var review = wizard.Review;
        var rows = review.Rows;
        List<CreatorRowViewModel> before = [.. review.Rows];
        var peacemaker = review.Rows.Single(r => r.Name == "Peacemaker");
        var changed = new List<string?>();
        peacemaker.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var others = review.Rows.Where(r => r != peacemaker).ToList();
        var othersChanged = false;
        foreach (var other in others)
        {
            other.PropertyChanged += (_, _) => othersChanged = true;
        }

        await peacemaker.ToggleConfirmCommand.ExecuteAsync(null);

        Assert.Same(rows, review.Rows);
        Assert.Equal(before.OrderBy(r => r.Name), review.Rows.OrderBy(r => r.Name), ReferenceEqualityComparer.Instance);
        Assert.True(peacemaker.IsConfirmed);
        Assert.Contains("", changed); // the row tells its bindings to read everything again
        Assert.False(othersChanged); // the rows the correction didn't change aren't touched
    }

    [Fact]
    public async Task AConfirmedCreator_IsNotOfferedNotACreator()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);

        await review.Rows[0].ToggleConfirmCommand.ExecuteAsync(null);

        Assert.False(review.Rows[0].CanIgnore);
    }

    [Fact]
    public async Task TickedFiles_MoveToANewCreator_AndUndoPutsThemBack()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        var row = review.Rows[0];

        row.ToggleFilesCommand.Execute(null);
        Assert.Equal(["simsTrouble_Top.package", "simsTrouble_WavyBob_Hair.package"], row.VisibleFiles.Select(f => f.FileName));
        Assert.Equal((@"Mods\CAS\", "2 files"), (row.VisibleFiles[0].Folder, row.FilesInfoText));
        row.VisibleFiles[0].IsSelected = true;
        Assert.Equal((1, "1 file ticked", true), (review.SelectedCount, review.SelectionText, row.AllMixed));

        review.MoveSelectedCommand.Execute(null);
        var picker = Assert.IsType<CreatorPickerViewModel>(review.Picker);
        Assert.Equal("Move simsTrouble_Top.package to", picker.Title);
        Assert.DoesNotContain("simsTrouble", picker.Suggested.Concat(picker.Nearby).Concat(picker.Matches).Select(m => m.Name)); // it is already there
        Assert.True(picker.ShowUnknown); // the file has a creator, so it can be sent to Unknown
        picker.SearchText = "Bella";
        Assert.Empty(picker.Matches);
        Assert.Equal((true, "New creator “Bella”"), (picker.CanCreate, picker.CreateText));
        await picker.CreateCommand.ExecuteAsync(null);

        Assert.Null(review.Picker);
        Assert.Equal((0, "Moved 1 file to Bella."), (review.SelectedCount, review.Notice));
        var bella = Assert.Single(review.Rows, r => r.Name == "Bella");
        Assert.Equal(("1", "100%", "files you moved here", true), (bella.FilesText, bella.PercentText, bella.Basis, bella.IsConfirmed));
        var simsTrouble = Assert.Single(review.Rows, r => r.Name == "simsTrouble");
        Assert.True(simsTrouble.IsExpanded); // stays open across the reload
        Assert.Equal(["simsTrouble_WavyBob_Hair.package"], simsTrouble.VisibleFiles.Select(f => f.FileName));

        await review.UndoCommand.ExecuteAsync(null);

        Assert.Equal(("simsTrouble", "2"), (Assert.Single(review.Rows).Name, review.Rows[0].FilesText));
    }

    [Fact]
    public async Task AMovedFile_SaysSetByYou_AndResetHandsItBack()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        review.Rows[0].ToggleFilesCommand.Execute(null);
        review.Rows[0].VisibleFiles[0].IsSelected = true;
        review.MoveSelectedCommand.Execute(null);
        review.Picker!.SearchText = "Bella"; // opened just above
        await review.Picker.SubmitCommand.ExecuteAsync(null);

        var bella = review.Rows.Single(r => r.Name == "Bella");
        bella.ToggleFilesCommand.Execute(null);
        var file = Assert.Single(bella.VisibleFiles);
        Assert.True(file.IsSetByYou);
        Assert.Equal("", file.Why);
        Assert.False(review.Rows.Single(r => r.Name == "simsTrouble").VisibleFiles[0].IsSetByYou);

        await file.ResetCommand.ExecuteAsync(null);

        Assert.Equal("2", Assert.Single(review.Rows).FilesText);
    }

    [Fact]
    public async Task LooseFiles_CanBeAssignedToAnExistingCreator()
    {
        using var harness = new ShellHarness();
        var (shell, wizard) = await OpenAsync(harness);
        var review = wizard.Review;

        review.ShowLooseFilesCommand.Execute(null);
        review.LooseFiles.Single(f => f.FileName == "sofa.package").IsSelected = true;
        Assert.Equal((1, "1 ticked"), (review.SelectedLooseCount, review.LooseSelectionText));
        review.MoveSelectedLooseCommand.Execute(null);
        var simsTrouble = Assert.Single(review.Picker!.Matches); // opened just above
        Assert.Equal("2 files", simsTrouble.CountText);
        await simsTrouble.ChooseCommand.ExecuteAsync(null);

        Assert.Equal("3", Assert.Single(review.Rows).FilesText);
        Assert.Equal(["top copy.package"], review.LooseFiles.Select(f => f.FileName));

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        Assert.Equal("simsTrouble", shell.Library.Groups.SelectMany(g => g.Items).Single(i => i.FileName == "sofa.package").Creator?.Name);
    }

    [Fact]
    public async Task MergeInto_UsesThePicker_WithoutTheCreatorItself()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);

        review.Rows[0].MergeIntoCommand.Execute(null);
        var picker = Assert.IsType<CreatorPickerViewModel>(review.Picker);
        Assert.Equal("Merge simsTrouble into", picker.Title);
        Assert.Empty(picker.Matches);
        picker.SearchText = "SimsTrouble Studio";
        await picker.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(("SimsTrouble Studio", "2"), (Assert.Single(review.Rows).Name, review.Rows[0].FilesText));
    }

    [Fact]
    public async Task HeaderBox_TicksTheFilteredFiles_AndEscapeClosesThenClears()
    {
        using var harness = new ShellHarness();
        var review = await OpenReviewAsync(harness);
        var row = review.Rows[0];
        row.ToggleFilesCommand.Execute(null);

        row.FileFilter = "wavy";
        Assert.Equal("1 of 2 files match", row.FilesInfoText);
        row.ToggleAllCommand.Execute(null);
        Assert.Equal((1, true), (review.SelectedCount, row.AllOn));
        row.ClearFilterCommand.Execute(null);
        Assert.True(row.AllMixed);

        row.MoveFilesCommand.Execute(null); // ⋯ → Move files to…: all of them
        Assert.Equal(2, review.SelectedCount);
        Assert.Equal("Move 2 files to", review.Picker?.Title);

        review.EscapeCommand.Execute(null);
        Assert.Null(review.Picker);
        Assert.Equal(2, review.SelectedCount);
        review.EscapeCommand.Execute(null);
        Assert.Equal((0, false, false), (review.SelectedCount, row.AllOn, row.AllMixed));
    }

    [Fact]
    public async Task TickedCreators_AreConfirmedAtOnce_AndUndoUnconfirmsThem()
    {
        using var harness = new ShellHarness();
        await AddTwoCreatorsAsync(harness);
        var (_, wizard) = await OpenAsync(harness);
        var review = wizard.Review;
        Assert.Equal(3, review.Rows.Count);

        review.ToggleAllCreatorsCommand.Execute(null);
        Assert.Equal((3, true), (review.CheckedCount, review.AllCreatorsOn));
        review.Rows.Single(r => r.Name == "simsTrouble").IsChecked = false;
        Assert.Equal((2, false, true), (review.CheckedCount, review.AllCreatorsOn, review.AllCreatorsMixed));
        Assert.Equal(("2 creators ticked", "✓ Confirm 2"), (review.CheckedText, review.ConfirmCheckedText));

        var working = new List<bool>();
        var canContinue = new List<bool>();
        review.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CreatorReviewViewModel.IsWorking))
            {
                working.Add(review.IsWorking);
            }
        };
        wizard.ContinueCommand.CanExecuteChanged += (_, _) => canContinue.Add(wizard.ContinueCommand.CanExecute(null));
        await review.ConfirmCheckedCommand.ExecuteAsync(null);

        Assert.Equal([true, false], working);   // the loader showed while saving and detecting again
        Assert.Equal([false, true], canContinue); // and the preview waited for it
        Assert.Equal(["Aliaska", "Peacemaker"], review.Rows.Where(r => r.IsConfirmed).Select(r => r.Name).Order());
        Assert.All(review.Rows.Where(r => r.IsConfirmed), r => Assert.False(r.CanCheck || r.IsChecked)); // the button says it
        Assert.Equal((0, false), (review.CheckedCount, review.HasCheckedCreators));
        Assert.True(review.HasCheckableRows); // simsTrouble still is
        Assert.Equal("Confirmed 2 creators.", review.Notice);

        await review.UndoCommand.ExecuteAsync(null);

        Assert.All(review.Rows, r => Assert.False(r.IsConfirmed));
        Assert.Empty((await harness.Creators.GetRuleSetAsync()).KnownCreators);
    }

    [Fact]
    public async Task CreatorTicks_OutliveTheFilter_AndEscapeClearsThem()
    {
        using var harness = new ShellHarness();
        await AddTwoCreatorsAsync(harness);
        var review = await OpenReviewAsync(harness);
        review.Rows.Single(r => r.Name == "Peacemaker").IsChecked = true;

        review.SearchText = "sims";
        Assert.Equal((1, false, false), (review.CheckedCount, review.AllCreatorsOn, review.AllCreatorsMixed));
        review.SearchText = "";
        Assert.True(review.AllCreatorsMixed);

        review.EscapeCommand.Execute(null);

        Assert.Equal(0, review.CheckedCount);
        Assert.All(review.Rows, r => Assert.False(r.IsChecked));
    }

    [Fact]
    public async Task TheFirstDetection_ShowsTheLoader_AndTakesNoCorrections()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await harness.CreateShell().StartAsync(); // creates the database
        var review = new CreatorReviewViewModel(harness.Creators, [], TimeProvider.System, NullLogger.Instance);

        Assert.True(review.IsWorking);
        Assert.Equal("Looking for creators in 0 files…", review.LoaderText);
        await review.ConfirmCheckedCommand.ExecuteAsync(null); // ignored, not queued

        await review.LoadAsync();

        Assert.False(review.IsWorking);
        Assert.Equal("Updating creators…", review.LoaderText);
    }

    [Fact]
    public async Task TheSortDropdown_OrdersByFilesConfidenceOrName()
    {
        using var harness = new ShellHarness();
        await AddTwoCreatorsAsync(harness);
        var review = await OpenReviewAsync(harness);
        Assert.Equal("Sort: Most files", review.SortText);

        review.SetSortCommand.Execute(CreatorSort.Name);
        Assert.Equal(["Aliaska", "Peacemaker", "simsTrouble"], review.Rows.Select(r => r.Name));
        Assert.Equal("Sort: Name", review.SortText);

        review.SetSortCommand.Execute(CreatorSort.LeastSure);
        Assert.Equal("simsTrouble", review.Rows[0].Name); // 60%, the others 86%
        review.SetSortCommand.Execute(CreatorSort.MostSure);
        Assert.Equal("simsTrouble", review.Rows[^1].Name);
    }

    /// <summary>Two more creators the detector is fairly sure of (folder + bracket tag, 86%).</summary>
    private static async Task AddTwoCreatorsAsync(ShellHarness harness)
    {
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Peacemaker\[Peacemaker] Sofa.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Aliaska\[Aliaska] Lamp.package"));
    }

    private static async Task<CreatorReviewViewModel> OpenReviewAsync(ShellHarness harness) => (await OpenAsync(harness)).Wizard.Review;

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
