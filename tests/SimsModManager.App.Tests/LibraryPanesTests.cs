using System.Globalization;
using NSubstitute;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Classification;
using static SimsModManager.App.Tests.TestItems;

namespace SimsModManager.App.Tests;

/// <summary>
/// The sidebar, and the three panes working together in the shell on a real scanned sandbox: hair and top by
/// simsTrouble, the top's duplicate, and a "Velvet Sofa" with an in-game name.
/// </summary>
public sealed class LibraryPanesTests
{
    [Fact]
    public void Sidebar_CountsEveryRow()
    {
        var sidebar = new SidebarViewModel();

        sidebar.Load(Sample(), FirstScan.AddMinutes(1));

        Assert.Equal([("All items", 6), ("Recently added", 1)], sidebar.Top.Select(e => (e.Label, e.Count)));
        Assert.Equal(
            [("Create-a-Sim", 3), ("Hair", 2), ("Tops", 1), ("Build/Buy", 1), ("Script mods", 1), ("Gameplay / Tuning", 1)],
            sidebar.Categories.Select(e => (e.Label, e.Count)));
        Assert.Equal([("simsTrouble", 3), ("PixelPeach", 1), ("Unknown creator", 2)], sidebar.Creators.Select(e => (e.Label, e.Count)));
        Assert.Equal([("Problems", 1), ("Duplicates", 1), ("Disabled", 0), ("Locked", 0), ("Merged", 0)], sidebar.Statuses.Select(e => (e.Label, e.Count)));
        Assert.True(sidebar.Top[0].IsActive);
        Assert.False(sidebar.HasMoreCreators);
    }

    [Fact]
    public void Sidebar_SelectingARow_RaisesItsScope_AndLabelsTheChip()
    {
        var sidebar = new SidebarViewModel();
        sidebar.Load(Sample(), FirstScan);
        LibraryScope? raised = null;
        sidebar.ScopeSelected += (_, scope) => raised = scope;
        var hair = sidebar.Categories.Single(e => e.Label == "Hair");

        hair.SelectCommand.Execute(null);

        Assert.Equal(LibraryScope.ForSubcategory(CasSubcategory.Hair), raised);
        Assert.True(hair.IsActive);
        Assert.False(sidebar.Top[0].IsActive);
        Assert.Equal("Category: Hair", sidebar.CategoryChipText);
        Assert.Equal("Creator", sidebar.CreatorChipText);

        sidebar.Statuses[0].SelectCommand.Execute(null);
        Assert.Equal("Status: Problems", sidebar.StatusChipText);
        Assert.False(sidebar.IsCategoryFiltered);
    }

    [Fact]
    public void Sidebar_CollapsingCreateASim_HidesItsSubcategories()
    {
        var sidebar = new SidebarViewModel();
        sidebar.Load(Sample(), FirstScan);
        var cas = sidebar.Categories[0];

        cas.ToggleCommand.Execute(null);

        Assert.False(cas.IsExpanded);
        Assert.Equal("▸", cas.ExpanderGlyph);
        Assert.All(sidebar.Categories.Where(e => e.Parent == cas), e => Assert.False(e.IsVisible));
        Assert.True(sidebar.Categories.Single(e => e.Label == "Build/Buy").IsVisible);
    }

    [Fact]
    public void Sidebar_ShowsTheTopCreators_ThenAll()
    {
        var items = Enumerable.Range(0, 12).SelectMany(n => Enumerable.Repeat($"Creator{n:00}", 12 - n))
            .Select((name, i) => Item($"{name}_Item{i}.package")).ToList();
        items.Add(Item("hair.package"));
        var sidebar = new SidebarViewModel();
        sidebar.Load(items, FirstScan);

        Assert.Equal(SidebarViewModel.TopCreators + 1, sidebar.Creators.Count); // plus Unknown, always
        Assert.Equal("Unknown creator", sidebar.Creators[^1].Label);
        Assert.Equal("12 · See all", sidebar.CreatorsActionText);
        Assert.Equal(13, sidebar.AllCreators.Count);

        sidebar.ToggleAllCreatorsCommand.Execute(null);
        Assert.Equal(13, sidebar.Creators.Count);
        Assert.Equal("Show fewer", sidebar.CreatorsActionText);
    }

    [Fact]
    public void Sidebar_Reload_KeepsItsRows_WithNewCounts_AndWhatWasCollapsed()
    {
        var items = Sample();
        var sidebar = new SidebarViewModel();
        sidebar.Load(items, FirstScan);
        List<NavEntry> before = [.. sidebar.Top, .. sidebar.Categories, .. sidebar.Creators, .. sidebar.Statuses];
        var categories = sidebar.Categories;
        var cas = sidebar.Categories[0];
        cas.ToggleCommand.Execute(null);
        var allItems = sidebar.Top[0];
        var counts = new List<int>();
        allItems.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NavEntry.Count))
            {
                counts.Add(allItems.Count);
            }
        };

        sidebar.Load([.. items.Where(i => !i.FileName.Contains("Braids", StringComparison.Ordinal))], FirstScan);

        Assert.Same(categories, sidebar.Categories); // edited in place, not replaced
        Assert.Equal(before, [.. sidebar.Top, .. sidebar.Categories, .. sidebar.Creators, .. sidebar.Statuses], ReferenceEqualityComparer.Instance);
        Assert.Equal([items.Count - 1], counts);
        Assert.Equal((items.Count - 1).ToString("N0", CultureInfo.CurrentCulture), allItems.CountText);
        Assert.False(cas.IsExpanded); // still collapsed after the reload
    }

    [Fact]
    public void Sidebar_KeepsTheScopeAcrossReloads_UnlessItEmptied()
    {
        var items = Sample();
        var sidebar = new SidebarViewModel();
        sidebar.Load(items, FirstScan);
        sidebar.Statuses[1].SelectCommand.Execute(null); // Duplicates

        sidebar.Load(items, FirstScan);
        Assert.Equal(LibraryScope.Duplicates, sidebar.ActiveScope);

        // Duplicates is a page (Phase 8): with none left it stays open on its "No duplicates" state.
        sidebar.Load([.. items.Where(i => !i.IsDuplicate)], FirstScan);
        Assert.Equal(LibraryScope.Duplicates, sidebar.ActiveScope);

        // A filter that empties falls back to All items.
        var creator = sidebar.Creators[0].Scope;
        sidebar.Creators[0].SelectCommand.Execute(null);
        sidebar.Load([.. items.Where(i => i.Creator?.Key != creator.CreatorKey)], FirstScan);
        Assert.Equal(LibraryScope.All, sidebar.ActiveScope);
    }

    [Fact]
    public async Task Shell_LoadsThePanes_FromTheScan()
    {
        using var harness = new ShellHarness();
        var shell = await StartWithLibraryAsync(harness);

        Assert.Equal(4, shell.Library.MatchCount);
        Assert.Equal(["simsTrouble", "Unknown creator"], shell.Library.Groups.Select(g => g.Title));
        Assert.Equal(("Duplicates", 1), (shell.Sidebar.Statuses[1].Label, shell.Sidebar.Statuses[1].Count)); // groups, not files
        Assert.Equal(("simsTrouble", 2), (shell.Sidebar.Creators[0].Label, shell.Sidebar.Creators[0].Count));
        Assert.True(shell.Details.IsNone);
    }

    [Fact]
    public async Task Shell_PickingASidebarRow_FiltersTheLibrary()
    {
        using var harness = new ShellHarness();
        var shell = await StartWithLibraryAsync(harness);

        shell.Sidebar.Categories.Single(e => e.Label == "Build/Buy").SelectCommand.Execute(null);

        Assert.Equal("Build/Buy", shell.Library.Title);
        // Cards show the file name; the in-game name is read only for the details pane.
        Assert.Equal(["sofa.package"], shell.Library.Groups.SelectMany(g => g.Items).Select(i => i.FileName));
    }

    [Fact]
    public async Task Shell_SelectingACard_ShowsItsDetails_WithTheInGameName()
    {
        using var harness = new ShellHarness();
        var shell = await StartWithLibraryAsync(harness);
        var sofa = Cards(shell).Single(c => c.Item.FileName == "sofa.package");

        shell.Library.Click(sofa, toggle: false, range: false);
        await shell.Details.Loading;

        Assert.Equal("1 selected", shell.SelectionText);
        Assert.True(shell.Details.IsSingle);
        Assert.Equal("Velvet Sofa", shell.Details.Title); // read from the package's string table
        Assert.True(shell.Details.HasInGameName);
        Assert.Equal(@"Mods\BB\sofa.package", shell.Details.PathText);
        Assert.Equal("Build/Buy", shell.Details.CategoryText);
        Assert.False(shell.Details.HasCreator);
        Assert.Contains(shell.Details.Resources, r => r.Name == "String table");
        Assert.StartsWith("Package contents", shell.Details.ResourcesHeader, StringComparison.Ordinal);
        await harness.Thumbnails.Received(1).AcquireAsync(sofa.Item, DetailsViewModel.HeroWidth, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shell_SeveralSelected_ShowsTheirTotal()
    {
        using var harness = new ShellHarness();
        var shell = await StartWithLibraryAsync(harness);

        shell.Library.SelectAllCommand.Execute(null);

        Assert.Equal("4 selected", shell.SelectionText);
        Assert.True(shell.Details.IsMultiple);
        Assert.False(shell.Details.IsSingle);
        Assert.Equal("4 items selected", shell.Details.MultipleTitle);

        shell.Library.ClearSelectionCommand.Execute(null);
        Assert.Equal("", shell.SelectionText);
        Assert.True(shell.Details.IsNone);
    }

    [Fact]
    public async Task Shell_Details_ShowInExplorer_UsesTheFullPath()
    {
        using var harness = new ShellHarness();
        var shell = await StartWithLibraryAsync(harness);
        var hair = Cards(shell).Single(c => c.Name == "Wavy Bob Hair");
        shell.Library.Click(hair, toggle: false, range: false);

        shell.Details.RevealInExplorerCommand.Execute(null);
        await shell.Details.CopyPathCommand.ExecuteAsync(null);

        var path = Path.Combine(harness.Game.Mods, @"CAS\simsTrouble_WavyBob_Hair.package");
        harness.SystemShell.Received(1).RevealInExplorer(path);
        await harness.SystemShell.Received(1).CopyTextAsync(path);
        Assert.Equal("simsTrouble", shell.Details.CreatorName);
        Assert.Equal("Hair", shell.Details.SubcategoryText);
    }

    private static List<CardViewModel> Cards(MainWindowViewModel shell) =>
        [.. shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards)];

    private static async Task<MainWindowViewModel> StartWithLibraryAsync(ShellHarness harness)
    {
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        shell.Library.AvailableWidth = 800;
        return shell;
    }
}
