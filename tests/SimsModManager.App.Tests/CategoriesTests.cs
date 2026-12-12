using NSubstitute;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;

namespace SimsModManager.App.Tests;

/// <summary>
/// Renaming categories (Feature C) through the shell, on a scanned sandbox (CAS\simsTrouble_WavyBob_Hair,
/// CAS\simsTrouble_Top, "top copy", BB\sofa) and a real DB: the Categories screen, the library's labels, and organize.
/// </summary>
public sealed class CategoriesTests
{
    private static readonly CategoryKey Cas = new(Category.CreateASim);
    private static readonly CategoryKey Hair = new(Category.CreateASim, CasSubcategory.Hair);

    [Fact]
    public async Task ThePencil_OpensCategoriesAtItsRow_AndSavingRenamesEverywhere()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var hairRow = shell.Sidebar.Categories.Single(e => e.Label == "Hair");
        hairRow.SelectCommand.Execute(null);
        Assert.True(hairRow.CanEdit);

        hairRow.EditCommand.Execute(null);
        await OpenedAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        Assert.Equal(Hair, screen.Focused?.Key);
        Assert.Equal("No changes", screen.ChangesText);
        Assert.False(screen.SaveCommand.CanExecute(null));

        Row(screen, Cas).Name = "CAS";
        Row(screen, Hair).Name = "Hairstyles";
        Assert.Equal("2 changes", screen.ChangesText);
        Assert.Equal("was Create-a-Sim", Row(screen, Cas).WasText);
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;

        Assert.Null(shell.Overlay);
        Assert.Contains(shell.Sidebar.Categories, e => e.Label == "CAS" && e.IsCategory);
        var renamed = Assert.Single(shell.Sidebar.Categories, e => e.Label == "Hairstyles");
        Assert.True(renamed.IsActive); // still on the renamed category
        Assert.Equal("CAS › Hairstyles", shell.Library.Scope.Title);
        Assert.Equal("Hairstyles", Assert.Single(Cards(shell)).Tag);
        Assert.Equal("Hairstyles", (await harness.Categories.GetAsync(shell.CurrentLibrary!.Id)).NameOf(Hair)); // saved for good
    }

    [Fact]
    public async Task NamesWithProblems_CantBeSaved_AndResetPutsTheBuiltInNameBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        var cas = Row(screen, Cas);

        cas.Name = "tray";
        Assert.Equal("“Tray” is the game's own folder for saved Sims and lots.", cas.NameProblem);
        Assert.False(screen.SaveCommand.CanExecute(null));

        cas.Name = "Build/Buy";
        Assert.Equal("Another category already uses the folder name “Build-Buy”.", cas.NameProblem);
        Row(screen, new(Category.BuildBuy)).Name = "Furniture"; // freeing the name fixes the other row
        Assert.Equal("", cas.NameProblem);
        Assert.Equal("Folder: Build-Buy", cas.FolderHint);
        Assert.True(screen.SaveCommand.CanExecute(null));

        cas.ShortName = "bb";
        Assert.Equal("Another category already uses the short name “bb”.", cas.ShortNameProblem);
        cas.ResetCommand.Execute(null);
        Assert.Equal(("Create-a-Sim", "CAS", false), (cas.Name, cas.ShortName, cas.IsRenamed));
        Assert.Equal("1 change", screen.ChangesText); // Furniture is left

        screen.CancelCommand.Execute(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;
        Assert.Null(shell.Overlay);
        Assert.True((await harness.Categories.GetAsync(shell.CurrentLibrary!.Id)).IsEmpty); // cancel saves nothing
    }

    [Fact]
    public async Task TheScreen_StartsFromTheSavedNames_NotTheShellsCopy()
    {
        // A save whose library reload hasn't finished (or failed) leaves the shell's names stale; saving again from
        // them would put the earlier rename back, since a save replaces every name.
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var saved = Core.Categories.CategoryCatalog.Default.With(new(Hair, "Hairstyles"));
        await harness.Categories.SaveAsync(shell.CurrentLibrary!.Id, saved, DateTime.UtcNow);

        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        Row(screen, Cas).Name = "CAS";
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;

        var names = await harness.Categories.GetAsync(shell.CurrentLibrary!.Id);
        Assert.Equal(("CAS", "Hairstyles"), (names.NameOf(Cas), names.NameOf(Hair)));
    }

    [Fact]
    public async Task TheNotice_CountsTheFilesThatMoveToTheNewFolder()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await new TestKit.PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"Build-Buy\Pierisim\lamp.package"));
        var shell = await StartAsync(harness, sandbox: false);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);

        Row(screen, new(Category.BuildBuy)).Name = "Furniture";

        Assert.Equal("Next time you organize: 1 file already in “Build-Buy” move to “Furniture”. The preview shows each one before anything moves.", screen.MoveNotice);
        Row(screen, Hair).Name = "Hairstyles";
        Assert.StartsWith("Next time you organize: 1 file", screen.MoveNotice, StringComparison.Ordinal); // hair isn't in a "Hair" folder yet
    }

    [Fact]
    public async Task TheSearch_ShowsMatchingRows_AndTheirCategory()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);

        screen.Search = "hair";

        Assert.Equal(["Create-a-Sim", "Hair", "Facial hair"], screen.Rows.Where(r => r.IsShown).Select(r => r.Name));
    }

    [Fact]
    public async Task InTheWizard_RenamingPlansAgain_AndClosingReloadsTheLibrary()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        var preview = wizard.Preview;
        Assert.Equal("Built-in names and folders", preview.CategoriesSummary);
        Assert.Contains(preview.Plan!.Moves, m => m.To.StartsWith(@"Mods\Create-a-Sim\", StringComparison.Ordinal));

        var editing = preview.EditCategoriesCommand.ExecuteAsync(null);
        var screen = Assert.IsType<CategoriesViewModel>(wizard.Sheet);
        Row(screen, Cas).Name = "Sims stuff";
        await screen.SaveCommand.ExecuteAsync(null);
        await editing;

        Assert.Null(wizard.Sheet);
        Assert.Equal("1 renamed", preview.CategoriesSummary);
        Assert.DoesNotContain(preview.Plan!.Moves, m => m.To.Contains("Create-a-Sim", StringComparison.Ordinal));
        Assert.Contains(preview.Plan.Moves, m => m.To.StartsWith(@"Mods\Sims stuff\", StringComparison.Ordinal));

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        Assert.Contains(shell.Sidebar.Categories, e => e.Label == "Sims stuff");
    }

    // ---- a category's own folder (Feature F) ----

    [Fact]
    public async Task ChoosingAFolder_ForHair_SavesIt_MarksItsHeader_AndOrganizePutsHairThere()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        var hair = Row(screen, Hair);
        Assert.Equal("Template decides", hair.FolderText);
        Assert.True(Row(screen, new(Category.ScriptMod)).IsScriptMods);

        // ⋯ → Folder… opens the pop-up; the row changes only on "Use this".
        hair.EditFolderCommand.Execute(null);
        Assert.True(screen.IsEditingFolder);
        Assert.Equal("Folder for Hair", screen.EditTitle);
        harness.Dialogs.PickFolderAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns(Path.GetTempPath()); // outside Mods
        await screen.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Equal("Pick a folder inside Mods (not Mods itself).", screen.DraftFolderProblem);
        Assert.False(screen.UseFolderCommand.CanExecute(null));
        harness.Dialogs.PickFolderAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns(Path.Combine(harness.Game.Mods, "CAS"));
        await screen.ChooseFolderCommand.ExecuteAsync(null);
        Assert.True(screen.DraftOwnFolder);
        Assert.Equal("Template decides", hair.FolderText); // not yet
        Assert.StartsWith(@"Hair goes into Mods\CAS", screen.DraftFolderPreview, StringComparison.Ordinal);
        screen.UseFolderCommand.Execute(null);
        Assert.False(screen.IsShowingPopup);

        Assert.Equal(@"Mods\CAS", hair.FolderText);
        Assert.False(hair.HasFolderProblem);
        Assert.Equal("1 change", screen.ChangesText);
        Assert.StartsWith("Next time you organize, files go to the new folders.", screen.MoveNotice, StringComparison.Ordinal); // the hair is in CAS already
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;
        Assert.Equal("CAS", (await harness.Categories.GetAsync(shell.CurrentLibrary!.Id)).OwnFolderOf(Hair));

        shell.Library.SetGroupByCommand.Execute(GroupBy.Folder);
        var header = shell.Library.Rows.OfType<GroupHeaderRow>().Single(h => h.Title == @"Mods\CAS");
        Assert.Equal(("Hair folder", false), (header.CategoryFolderText, header.CanUseAsCategoryFolder));

        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        Assert.Equal("1 own folder", wizard.Preview.CategoriesSummary);
        Assert.DoesNotContain(wizard.Preview.Plan!.Moves, m => m.From.Contains("WavyBob", StringComparison.Ordinal)); // already in its folder
    }

    [Fact]
    public async Task UseAsCategoryFolder_OnAFolderHeader_GivesTheFolderToTheCategoryPicked()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        shell.Library.SetGroupByCommand.Execute(GroupBy.Folder);
        var header = shell.Library.Rows.OfType<GroupHeaderRow>().Single(h => h.Title == @"Mods\BB");
        Assert.True(header.CanUseAsCategoryFolder);

        shell.Library.UseAsCategoryFolderCommand.Execute(header);
        await OpenedAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        Assert.Equal(@"Which category is Mods\BB for? Click “Use here” on its row.", screen.PendingText);
        var buildBuy = Row(screen, new(Category.BuildBuy));
        Assert.True(buildBuy.CanUsePendingFolder);
        Assert.False(Row(screen, new(Category.ScriptMod)).CanUsePendingFolder);

        buildBuy.UsePendingFolderCommand.Execute(null);
        Assert.False(screen.HasPendingFolder);
        Assert.Equal(@"Mods\BB", buildBuy.FolderText);
        Row(screen, Hair).Folder = "bb"; // the same folder twice
        Assert.Equal(@"Build-Buy already uses Mods\BB.", Row(screen, Hair).FolderProblem);
        Assert.False(screen.SaveCommand.CanExecute(null));
        Row(screen, Hair).EditFolderCommand.Execute(null);
        Assert.Equal(@"Build-Buy already uses Mods\BB.", screen.DraftFolderProblem);
        screen.UseTemplateDraftCommand.Execute(null);
        screen.UseFolderCommand.Execute(null);
        Assert.Equal("Template decides", Row(screen, Hair).FolderText);
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoryFolderCommand.ExecutionTask!;

        Assert.Equal("BB", (await harness.Categories.GetAsync(shell.CurrentLibrary!.Id)).OwnFolderOf(new(Category.BuildBuy)));
    }

    // ---- your own categories (Feature D) ----

    [Fact]
    public async Task MoveToCategory_WithANewName_MakesTheCategory_ShowsTheFilesInIt_AndOrganizeSortsByIt()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var sofa = Cards(shell).Single(c => c.Item.FileName == "sofa.package");
        shell.Library.Click(sofa, toggle: false, range: false);
        Assert.Equal("Move to category…", shell.Library.MoveToCategoryMenuText);
        Assert.False(shell.Library.ResetCategoryCommand.CanExecute(null));

        shell.Library.MoveToCategoryCommand.Execute(null);
        var picker = Assert.IsType<CategoryPickerViewModel>(shell.Library.CategoryPicker);
        picker.SearchText = "build";
        Assert.Equal("Build/Buy", picker.Matches[0].Path);
        picker.SearchText = "build/buy";
        Assert.False(picker.CanCreate); // that one exists
        picker.SearchText = "Tray";
        Assert.Equal("“Tray” is the game's own folder for saved Sims and lots.", picker.CreateProblem);
        picker.SearchText = "Holiday";
        Assert.True(picker.CanCreate);
        await picker.SubmitCommand.ExecuteAsync(null);
        await shell.LastOperation;

        Assert.Null(shell.Library.CategoryPicker);
        var holiday = Assert.Single((await harness.Categories.GetAsync(shell.CurrentLibrary!.Id)).Customs);
        Assert.Equal(("Holiday", null), (holiday.Name, holiday.Parent));
        Assert.StartsWith("Put 1 file in “Holiday”.", shell.Library.Notice, StringComparison.Ordinal);
        Assert.Equal(1, shell.Sidebar.Categories.Single(e => e.Label == "Holiday").Count);
        var card = Cards(shell).Single(c => c.Item.FileName == "sofa.package");
        Assert.Equal(("Holiday", "Build/Buy"), (card.Item.Tag, card.Item.DetectedLabel));

        shell.Details.Show([card.Item]);
        Assert.Equal(("CATEGORY · YOU CHOSE THIS", "Detected: Build/Buy", "Reset to Build/Buy"),
            (shell.Details.CategoryHeader, shell.Details.DetectedText, shell.Details.ResetCategoryText));

        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        Assert.Contains(wizard.Preview.Plan!.Moves, m => m.From.EndsWith("sofa.package", StringComparison.Ordinal) && m.To.Contains(@"\Holiday\", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResetAndUndo_PutTheFileBack_InTheDetectedCategory()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        shell.Library.Click(Cards(shell).Single(c => c.Item.FileName == "sofa.package"), toggle: false, range: false);
        shell.Library.MoveToCategoryCommand.Execute(null);
        shell.Library.CategoryPicker!.SearchText = "tuning";
        await shell.Library.CategoryPicker.Matches.Single().ChooseCommand.ExecuteAsync(null);
        await shell.LastOperation;
        Assert.Equal("Gameplay / Tuning", Cards(shell).Single(c => c.Item.FileName == "sofa.package").Item.Tag);

        await shell.Library.UndoNoticeCommand.ExecuteAsync(null);
        await shell.LastOperation;
        Assert.Empty(await harness.Categories.AssignmentsAsync(shell.CurrentLibrary!.Id));

        shell.Library.Click(Cards(shell).Single(c => c.Item.FileName == "sofa.package"), toggle: false, range: false);
        shell.Library.MoveToCategoryCommand.Execute(null);
        shell.Library.CategoryPicker!.SearchText = "tuning";
        await shell.Library.CategoryPicker.Matches.Single().ChooseCommand.ExecuteAsync(null);
        await shell.LastOperation;
        shell.Details.Show([Cards(shell).Single(c => c.Item.FileName == "sofa.package").Item]);
        shell.Details.ResetCategoryCommand.Execute(null);
        await shell.LastOperation;
        Assert.Empty(await harness.Categories.AssignmentsAsync(shell.CurrentLibrary!.Id));
        Assert.Equal("Build/Buy", Cards(shell).Single(c => c.Item.FileName == "sofa.package").Item.Tag);
    }

    [Fact]
    public async Task OnTheScreen_ANewSubcategory_IsSaved_AndDeletingOneSendsItsFilesBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);

        screen.AddNewCommand.Execute(null);
        screen.NewName = "tops";
        screen.NewParent = screen.ParentChoices.Single(p => p.Key == Cas);
        Assert.Equal("Another subcategory already uses the folder name “tops”.", screen.NewProblem);
        Assert.False(screen.NewHasColor);
        screen.NewName = "Long hair";
        Assert.Equal(@"Folder: Mods\Create-a-Sim\Long hair · inside Create-a-Sim's own folder if it has one", screen.NewFolderText);
        screen.CreateCommand.Execute(null);

        var row = screen.Rows.Single(r => r.Name == "Long hair");
        Assert.True((row.IsCustom, row.IsSubcategory) == (true, true));
        Assert.Equal(screen.Rows.IndexOf(Row(screen, new(Category.CreateASim, CasSubcategory.Other))) + 1, screen.Rows.IndexOf(row));
        Assert.Equal("1 change", screen.ChangesText);
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;
        var saved = await harness.Categories.GetAsync(shell.CurrentLibrary!.Id);
        var longHair = Assert.Single(saved.Customs).Key;
        Assert.Equal(Cas, saved.ParentOf(longHair));

        // A file in it, then the category deleted: the file is back in Hair.
        shell.Library.Click(Cards(shell).Single(c => c.Item.FileName.Contains("WavyBob", StringComparison.Ordinal)), toggle: false, range: false);
        shell.Library.MoveToCategoryCommand.Execute(null);
        shell.Library.CategoryPicker!.SearchText = "long";
        await shell.Library.CategoryPicker.Matches.Single(m => m.Key == longHair).ChooseCommand.ExecuteAsync(null);
        await shell.LastOperation;
        Assert.Equal("Create-a-Sim › Long hair", shell.Sidebar.Categories.Single(e => e.Label == "Long hair").Scope.Title);

        await OpenAsync(shell);
        screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        Row(screen, longHair).DeleteCommand.Execute(null);
        Assert.Equal("Delete “Long hair”?", screen.DeleteTitle);
        Assert.StartsWith("Its 1 file goes back to what the app detected: Hair (1).", screen.DeleteText, StringComparison.Ordinal);
        screen.ConfirmDeleteCommand.Execute(null);
        Assert.DoesNotContain(screen.Rows, r => r.Key == longHair);
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;

        Assert.Empty((await harness.Categories.GetAsync(shell.CurrentLibrary!.Id)).Customs);
        Assert.Empty(await harness.Categories.AssignmentsAsync(shell.CurrentLibrary!.Id));
        Assert.Equal("Hair", Cards(shell).Single(c => c.Item.FileName.Contains("WavyBob", StringComparison.Ordinal)).Item.Tag);
    }

    [Fact]
    public async Task TheMenusRename_ChangesTheRowOnlyOnKeep_AndRefusesANameInUse()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        var cas = Row(screen, Cas);

        cas.RenameCommand.Execute(null);
        Assert.True(screen.IsRenaming);
        Assert.True(screen.DraftHasShortName);
        Assert.Equal(("Create-a-Sim", "CAS"), (screen.DraftName, screen.DraftShortName));
        screen.DraftName = "Build/Buy"; // another category's
        Assert.Equal("Another category already uses the folder name “Build-Buy”.", screen.DraftNameProblem);
        Assert.False(screen.KeepRenameCommand.CanExecute(null));
        screen.CloseEditCommand.Execute(null);
        Assert.Equal("Create-a-Sim", cas.Name); // Cancel drops the draft
        Assert.Equal("No changes", screen.ChangesText);

        cas.RenameCommand.Execute(null);
        screen.DraftName = "Sims stuff";
        Assert.StartsWith("Folder name: Sims stuff.", screen.DraftNameInfo, StringComparison.Ordinal);
        screen.KeepRenameCommand.Execute(null);
        Assert.False(screen.IsShowingPopup);
        Assert.Equal("Sims stuff", cas.Name);
        Assert.Equal("1 change", screen.ChangesText);

        Row(screen, Hair).RenameCommand.Execute(null);
        Assert.False(screen.DraftHasShortName); // a subcategory has no short name
        screen.CloseEditCommand.Execute(null);

        cas.AddSubcategoryCommand.Execute(null); // ⋯ → New subcategory…
        Assert.True(screen.IsAddingNew);
        Assert.Equal(Cas, screen.NewParent?.Key);
        Assert.False(Row(screen, Hair).CanAddSubcategory);
    }

    [Fact]
    public async Task TwoAssignments_InARow_TheLibraryShowsTheLastOne()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var sofa = Cards(shell).Single(c => c.Item.FileName == "sofa.package").Item.Id;

        // The second starts while the first one's reload is still reading.
        var first = shell.AssignCategoryAsync(new CategoryAssignRequest([sofa], new(Category.Tuning)));
        var second = shell.AssignCategoryAsync(new CategoryAssignRequest([sofa], new(Category.PoseAnimation)));
        await Task.WhenAll(first, second);

        Assert.Equal(new CategoryKey(Category.PoseAnimation), Assert.Single(await harness.Categories.AssignmentsAsync(shell.CurrentLibrary!.Id)).Value);
        Assert.Equal(new CategoryKey(Category.PoseAnimation), Cards(shell).Single(c => c.Item.Id == sofa).Item.AssignedKey);
    }

    [Fact]
    public async Task AnOwnFolder_DeeperThanResourceCfgLoads_CantBeSaved()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await OpenAsync(shell);
        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);

        Row(screen, Hair).Folder = @"a\b\c\d\e\f";

        Assert.StartsWith(@"Mods\a\b\c\d\e\f is 6 folders deep", Row(screen, Hair).FolderProblem, StringComparison.Ordinal);
        Assert.False(screen.SaveCommand.CanExecute(null));
    }

    private static CategoryRowViewModel Row(CategoriesViewModel screen, CategoryKey key) => screen.Rows.Single(r => r.Key == key);

    private static async Task OpenAsync(MainWindowViewModel shell)
    {
        shell.Sidebar.ManageCategoriesCommand.Execute(null);
        await OpenedAsync(shell);
    }

    private static async Task OpenedAsync(MainWindowViewModel shell)
    {
        for (var wait = 0; shell.Overlay is not CategoriesViewModel && wait < 400; wait++)
        {
            await Task.Delay(5); // the names are read from the database first
        }
    }

    private static List<CardViewModel> Cards(MainWindowViewModel shell) =>
        [.. shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards)];

    private static async Task<MainWindowViewModel> StartAsync(ShellHarness harness, bool sandbox = true)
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
        shell.Library.AvailableWidth = 800;
        return shell;
    }
}
