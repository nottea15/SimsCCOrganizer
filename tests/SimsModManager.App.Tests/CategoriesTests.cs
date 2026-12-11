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
        await harness.Categories.SaveNamesAsync(shell.CurrentLibrary!.Id, saved, DateTime.UtcNow);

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
        Assert.Equal("Built-in names", preview.CategoriesSummary);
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

    private static CategoryRowViewModel Row(CategoriesViewModel screen, CategoryKey key) => screen.Rows.Single(r => r.Key == key);

    private static async Task OpenAsync(MainWindowViewModel shell)
    {
        shell.Sidebar.ManageCategoriesCommand.Execute(null);
        await OpenedAsync(shell);
    }

    private static async Task OpenedAsync(MainWindowViewModel shell)
    {
        while (shell.Overlay is not CategoriesViewModel && shell.OpenCategoriesCommand.IsRunning)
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
