using NSubstitute;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using static SimsModManager.App.Tests.TestItems;

namespace SimsModManager.App.Tests;

public sealed class LibraryViewModelTests
{
    private readonly IThumbnailCache _thumbnails = Substitute.For<IThumbnailCache>();
    private readonly ISystemShell _shell = Substitute.For<ISystemShell>();

    private LibraryViewModel Create(IReadOnlyList<LibraryItem>? items = null, double width = 800)
    {
        var vm = new LibraryViewModel(_thumbnails, _shell, TimeProvider.System) { SearchDelay = TimeSpan.FromMilliseconds(1) };
        vm.Load(items ?? Sample());
        vm.AvailableWidth = width;
        return vm;
    }

    private static List<CardViewModel> Cards(LibraryViewModel vm) => [.. vm.Rows.OfType<CardRow>().SelectMany(r => r.Cards)];

    private static CardViewModel Card(LibraryViewModel vm, string name) => Cards(vm).Single(c => c.Name == name);

    [Theory]
    [InlineData(100, 1)]
    [InlineData(311, 1)]  // two cards need 150 + 12 + 150 = 312
    [InlineData(312, 2)]
    [InlineData(800, 5)]  // (800 + 12) / 162 = 5.01
    public void Columns_AsManyAsFitAtTheMinimumWidth(double width, int columns) =>
        Assert.Equal(columns, Create(width: width).Columns);

    [Fact]
    public void Rows_AreAHeaderPerGroup_ThenChunksOfCards()
    {
        var vm = Create(width: 312); // 2 per row

        // simsTrouble (3 → 2 rows), PixelPeach (1), Unknown (2)
        Assert.Equal(
            [typeof(GroupHeaderRow), typeof(CardRow), typeof(CardRow), typeof(GroupHeaderRow), typeof(CardRow), typeof(GroupHeaderRow), typeof(CardRow)],
            vm.Rows.Select(r => r.GetType()));
        Assert.All(vm.Rows.OfType<CardRow>(), r => Assert.Equal(2, r.Columns));
        Assert.True(((GroupHeaderRow)vm.Rows[0]).IsFirst);
        Assert.False(((GroupHeaderRow)vm.Rows[3]).IsFirst);
        Assert.Equal(6, vm.MatchCount);
    }

    [Fact]
    public void Resizing_RebuildsRowsOnlyWhenTheColumnCountChanges()
    {
        var vm = Create(width: 800);
        List<LibraryRow> rows = [.. vm.Rows];

        vm.AvailableWidth = 820; // still 5 columns
        Assert.Equal(rows, vm.Rows, ReferenceEqualityComparer.Instance);

        vm.AvailableWidth = 1000; // 6
        Assert.Equal(6, vm.Columns);
        Assert.All(vm.Rows.OfType<CardRow>(), r => Assert.Equal(6, r.Columns));
        Assert.DoesNotContain(vm.Rows.OfType<CardRow>(), r => rows.Contains(r));
    }

    [Fact]
    public void Reload_WithTheSameItems_KeepsEveryRow()
    {
        var items = Sample();
        var vm = Create(items);
        List<LibraryRow> rows = [.. vm.Rows];

        vm.Load(items); // what a reload after a rescan with no changes does

        Assert.Equal(rows, vm.Rows, ReferenceEqualityComparer.Instance);
    }

    [Fact]
    public void Reload_AfterOneFileChanged_RebuildsOnlyTheRowsShowingIt()
    {
        var items = Sample();
        var vm = Create(items, width: 312); // 2 per row: simsTrouble's 3 items take 2 rows
        List<LibraryRow> rows = [.. vm.Rows];
        var sofa = items.Single(i => i.FileName.Contains("Sofa", StringComparison.Ordinal));
        var resized = Item(@"BB\PixelPeach_Sofa.package", Category.BuildBuy, size: 1, duplicate: true); // the rescan saw it change
        var changed = items.Select(i => i == sofa ? resized : i).ToList();

        vm.Load(changed);

        var sofaRow = vm.Rows.OfType<CardRow>().Single(r => r.Cards.Any(c => c.Item == resized));
        Assert.DoesNotContain(sofaRow, rows);
        Assert.Equal(rows.Count, vm.Rows.Count);
        Assert.Single(vm.Rows, r => !rows.Contains(r)); // every other row and header kept its object
    }

    [Fact]
    public void AKeptHeader_SelectsTheReloadedItems()
    {
        var vm = Create(Sample());
        var header = vm.Rows.OfType<GroupHeaderRow>().First();
        var reloaded = Sample(); // equal-looking groups, but new files (new ids)

        vm.Load(reloaded);
        Assert.Same(header, vm.Rows.OfType<GroupHeaderRow>().First());
        header.Owner.SelectGroupCommand.Execute(header);

        Assert.Equal(header.Group.Items.Select(i => i.Id).Order(), vm.SelectedItems.Select(i => i.Id).Order());
        Assert.All(vm.SelectedItems, i => Assert.Contains(i, reloaded));
    }

    [Fact]
    public void Cards_SurviveRegrouping_WithTheirSelection()
    {
        var vm = Create();
        var hair = Card(vm, "Wavy Bob Hair");
        vm.Click(hair, toggle: false, range: false);

        vm.GroupBy = GroupBy.Folder;

        Assert.Same(hair, Card(vm, "Wavy Bob Hair"));
        Assert.True(hair.IsSelected);
        Assert.Equal(["Mods", @"Mods\a\b\c\d\e\f", @"Mods\BB", @"Mods\CAS"], vm.Groups.Select(g => g.Title));
    }

    [Fact]
    public void Click_SelectsOne_CtrlToggles_ShiftSelectsARange()
    {
        var vm = Create();
        vm.Sort = SortOrder.Name;
        var changes = 0;
        vm.SelectionChanged += (_, _) => changes++;
        var visible = vm.Groups.SelectMany(g => g.Items).Select(i => i.DisplayName).ToList();
        CardViewModel At(int index) => Card(vm, visible[index]);

        vm.Click(At(0), toggle: false, range: false);
        Assert.Equal([visible[0]], vm.SelectedItems.Select(i => i.DisplayName));

        vm.Click(At(2), toggle: true, range: false);
        Assert.Equal([visible[0], visible[2]], vm.SelectedItems.Select(i => i.DisplayName));

        vm.Click(At(2), toggle: true, range: false); // Ctrl+click again: off
        Assert.Equal([visible[0]], vm.SelectedItems.Select(i => i.DisplayName));

        // Shift: from the last clicked card (2: Ctrl+click moves the anchor too, as in Explorer) to 4, in display
        // order, replacing the rest.
        vm.Click(At(4), toggle: false, range: true);
        Assert.Equal(visible.Skip(2).Take(3), vm.SelectedItems.Select(i => i.DisplayName));
        Assert.True(At(3).IsSelected);

        vm.Click(At(1), toggle: false, range: false);
        Assert.Single(vm.SelectedItems);
        Assert.False(At(3).IsSelected);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void SelectAll_SelectGroup_AndClear()
    {
        var vm = Create();

        vm.SelectAllCommand.Execute(null);
        Assert.Equal(6, vm.SelectedItems.Count);

        vm.SelectGroupCommand.Execute(vm.Rows.OfType<GroupHeaderRow>().First());
        Assert.Equal(3, vm.SelectedItems.Count);
        Assert.All(vm.SelectedItems, i => Assert.Equal("simsTrouble", i.Creator?.Name));

        vm.ClearSelectionCommand.Execute(null);
        Assert.Empty(vm.SelectedItems);
        Assert.False(vm.ClearSelectionCommand.CanExecute(null));
    }

    [Fact]
    public void RightClick_OnAnUnselectedCard_SelectsJustIt_ButKeepsASelectionItIsPartOf()
    {
        var vm = Create();
        vm.SelectAllCommand.Execute(null);

        vm.PrepareContextMenu(Card(vm, "Crop Top"));
        Assert.Equal(6, vm.SelectedItems.Count);

        vm.ClearSelectionCommand.Execute(null);
        vm.Click(Card(vm, "Crop Top"), toggle: false, range: false);
        vm.PrepareContextMenu(Card(vm, "Braids Hair"));
        Assert.Equal(["Braids Hair"], vm.SelectedItems.Select(i => i.DisplayName));
    }

    [Fact]
    public void Scope_FiltersTheGrid_AndDropsHiddenItemsFromTheSelection()
    {
        var vm = Create();
        vm.SelectAllCommand.Execute(null);

        vm.ShowScope(LibraryScope.ForCategory(Category.CreateASim));

        Assert.Equal("Create-a-Sim", vm.Title);
        Assert.Equal(3, vm.MatchCount);
        Assert.Equal("3 items", vm.CountText);
        Assert.Equal(3, vm.SelectedItems.Count);
    }

    [Fact]
    public async Task Search_IsAppliedAfterAPause_OnlyTheLastText()
    {
        var vm = Create();
        vm.SearchDelay.ToString(); // (1 ms in tests)

        vm.SearchText = "w";
        vm.SearchText = "wavy";
        await vm.PendingSearch;

        Assert.Equal(1, vm.MatchCount);
        Assert.False(vm.IsEmpty);

        vm.SearchText = "nothing like this";
        await vm.PendingSearch;
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task Reveal_NeedsExactlyOneItem_CopyTakesAll()
    {
        var vm = Create();
        Assert.False(vm.RevealInExplorerCommand.CanExecute(null));

        vm.Click(Card(vm, "Crop Top"), toggle: false, range: false);
        vm.RevealInExplorerCommand.Execute(null);
        _shell.Received(1).RevealInExplorer(Path.Combine(Mods, @"CAS\simsTrouble_Crop_Top.package"));

        vm.Click(Card(vm, "Braids Hair"), toggle: true, range: false);
        Assert.False(vm.RevealInExplorerCommand.CanExecute(null));
        await vm.CopyPathsCommand.ExecuteAsync(null);
        await _shell.Received(1).CopyTextAsync(Arg.Is<string>(s => s.Split(Environment.NewLine).Length == 2));
    }

    [Fact]
    public void Rescan_KeepsCardsOfUnchangedFiles_AndAnnouncesTheNewData()
    {
        var items = Sample();
        var vm = Create(items);
        var wavy = Card(vm, "Wavy Bob Hair");
        var braids = Card(vm, "Braids Hair");
        vm.Click(wavy, toggle: false, range: false);
        var announced = 0;
        vm.SelectionChanged += (_, _) => announced++;

        // A rescan builds new objects for every file; the braids file also changed on disk.
        var rescanned = items.Select(i => new LibraryItem(
            i.DisplayName == "Braids Hair" ? i.File with { SizeBytes = 7 } : i.File, GamePaths.FromUserSelection(Mods), i.IsDuplicate, i.Detected)).ToList();
        vm.Load(rescanned);

        Assert.Same(wavy, Card(vm, "Wavy Bob Hair")); // unchanged: same card, same thumbnail
        Assert.NotSame(braids, Card(vm, "Braids Hair"));
        Assert.Equal(1, announced);
        Assert.Same(rescanned[0], Assert.Single(vm.SelectedItems)); // the details pane gets the new data

        // The Shift anchor survives the rebuild: Wavy Bob → Crop Top is a range of two.
        vm.Click(Card(vm, "Crop Top"), toggle: false, range: true);
        Assert.Equal(["Wavy Bob Hair", "Crop Top"], vm.SelectedItems.Select(i => i.DisplayName));
    }

    [Fact]
    public void Reload_KeepsSelectionOfItemsStillThere()
    {
        var items = Sample();
        var vm = Create(items);
        vm.SelectAllCommand.Execute(null);

        vm.Load([.. items.Take(2)]);

        Assert.Equal(2, vm.SelectedItems.Count);
        Assert.Equal(2, Cards(vm).Count);
    }

    [Fact]
    public void HeaderFilters_TickedOptions_NarrowTheLibrary_AndEachOther()
    {
        IReadOnlyList<LibraryItem> items =
        [
            .. Sample(),
            Item(@"CAS\simsTrouble_Patreon_Hair.package", subcategory: CasSubcategory.Hair,
                zone: new ZoneInfo("https://www.patreon.com/file?h=1", "https://www.patreon.com/posts/wavy-hair-1")),
            Item(@"BB\zipped_chair.package", Category.BuildBuy, zone: new ZoneInfo(null, @"C:\Users\me\Downloads\chairs.zip")),
        ];
        var vm = Create(items);
        Assert.Equal(["Category", "Creator", "Source", "Status"], vm.Chips.Select(c => c.Text));
        Assert.Equal(8, vm.MatchCount);

        // Category: a category's tick keeps its subcategories too; a subcategory's keeps only it.
        Assert.Equal(["Create-a-Sim", "Hair", "Tops", "Build/Buy", "Script mods", "Gameplay / Tuning"], vm.CategoryFilter.Options.Select(o => o.Label));
        Assert.Equal((4, false, true), (vm.CategoryFilter.Options[0].Count, vm.CategoryFilter.Options[0].IsSub, vm.CategoryFilter.Options[1].IsSub));
        vm.CategoryFilter.Options.Single(o => o.Label == "Hair").IsChecked = true;
        Assert.Equal((3, "Category: Hair", true), (vm.MatchCount, vm.CategoryFilter.Text, vm.HasFilters));
        vm.CategoryFilter.Options.Single(o => o.Label == "Build/Buy").IsChecked = true; // any of them
        Assert.Equal((5, "Category: 2"), (vm.MatchCount, vm.CategoryFilter.Text));

        // Source: the site, a zip, or unknown. Chips narrow each other.
        Assert.Equal(["Patreon", LibraryItem.ZipSource, "Unknown"], vm.SourceFilter.Options.Select(o => o.Label));
        vm.SourceFilter.Options.Single(o => o.Label == LibraryItem.ZipSource).IsChecked = true;
        Assert.Equal("zipped_chair.package", Assert.Single(Cards(vm)).Item.FileName);

        // Status, and the creator search.
        vm.ClearFiltersCommand.Execute(null);
        Assert.Equal((8, false), (vm.MatchCount, vm.HasFilters));
        vm.StatusFilter.Options.Single(o => o.Key == "problems").IsChecked = true;
        vm.StatusFilter.Options.Single(o => o.Key == "duplicates").IsChecked = true;
        Assert.Equal(2, vm.MatchCount);
        vm.CreatorFilter.Search = "pixel";
        Assert.Equal(["PixelPeach"], vm.CreatorFilter.Options.Where(o => o.IsShown).Select(o => o.Label));

        // A reload keeps the ticks on options that are still there.
        vm.Load(items);
        Assert.Equal((2, "Status: 2"), (vm.MatchCount, vm.StatusFilter.Text));
    }
}
