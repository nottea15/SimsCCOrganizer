using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging.Abstractions;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.App.Views;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;
using SimsModManager.Core.Thumbnails;

namespace SimsModManager.App.Tests.Headless;

/// <summary>
/// Views load, bind to their ViewModels and show the right overlay. Set SMM_SNAPSHOT_DIR to also save each
/// rendered frame as a PNG (for comparing against design/ui-mockup.html by eye).
/// </summary>
[Collection("Avalonia")]
public sealed class ViewTests(AvaloniaSession avalonia)
{
    [Fact]
    public Task Shell_OnFirstStart_ShowsTheFirstRunScreen() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        harness.DefaultGameFolder = harness.Game;
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell };
        window.Show();

        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();

        var firstRun = Assert.Single(window.GetVisualDescendants().OfType<FirstRunView>());
        Assert.Same(shell.Overlay, firstRun.DataContext);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), box => box.Text == harness.Game.Root);
        Snapshot(window, "01-first-run");
        window.Close();
    });

    [Fact]
    public Task Shell_WithALibrary_ShowsTheShell() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell };
        window.Show();

        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(window.GetVisualDescendants().OfType<FirstRunView>());
        var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("4 files", texts);
        Assert.Contains("Game not running", texts);
        Snapshot(window, "02-shell");
        window.Close();
    });

    [Fact]
    public Task Library_ShowsCardsWithThumbnails_SidebarCounts_AndDetails() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        using var thumbnails = new ThumbnailCache(new ThumbnailStore(harness.Combine("thumbs")), NullLogger<ThumbnailCache>.Instance);
        harness.Thumbnails = thumbnails;
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        // The view reported its width, so cards were laid out in rows and realized (which starts their thumbnails).
        Assert.True(shell.Library.Columns > 1);
        var cards = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).ToList();
        Assert.Equal(4, window.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("libraryCard")));
        await Task.WhenAll(cards.Select(c => c.Loading));
        Dispatcher.UIThread.RunJobs();
        Assert.All(cards, c => Assert.True(c.HasThumbnail, c.Name));
        Assert.Equal(3, thumbnails.Count); // the top and its copy have the same content, so they share one bitmap

        var sidebarTexts = window.GetVisualDescendants().OfType<SidebarView>().Single()
            .GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Create-a-Sim", sidebarTexts);
        Assert.Contains("simsTrouble", sidebarTexts);
        Snapshot(window, "04-library");

        // A header chip's drop-down: tick boxes with counts; a tick narrows the grid and names itself on the chip.
        var categoryChip = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is FilterChipViewModel { Title: "Category" });
        Assert.NotNull(categoryChip.Flyout);
        categoryChip.Flyout.ShowAt(categoryChip);
        shell.Library.CategoryFilter.Options.Single(o => o.Label == "Hair").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Category: Hair ▾", categoryChip.Content);
        Assert.Single(shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards));
        Snapshot(window, "04b-filter-chip");
        categoryChip.Flyout.Hide();
        shell.Library.ClearFiltersCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        // Clicking a card in the view selects it and fills the details pane.
        var sofaCard = window.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Classes.Contains("libraryCard") && b.DataContext is CardViewModel { Item.FileName: "sofa.package" });
        var center = sofaCard.TranslatePoint(new Point(sofaCard.Bounds.Width / 2, 30), window) ?? default;
        window.MouseDown(center, Avalonia.Input.MouseButton.Left);
        window.MouseUp(center, Avalonia.Input.MouseButton.Left);
        await shell.Details.Loading;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("1 selected", shell.SelectionText);
        Assert.Contains("selected", sofaCard.Classes);
        var detailTexts = window.GetVisualDescendants().OfType<DetailsView>().Single()
            .GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Velvet Sofa", detailTexts);
        Assert.Contains(@"Mods\BB\sofa.package", detailTexts);
        Assert.True(shell.Details.HasHero);
        Snapshot(window, "05-details");
        window.Close();
    });

    [Fact]
    public Task DisabledCards_UndoLink_Banners_AndTheHistoryPage() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await File.WriteAllTextAsync(harness.Game.LocalThumbCache, "stale");
        using var thumbnails = new ThumbnailCache(new ThumbnailStore(harness.Combine("thumbs")), NullLogger<ThumbnailCache>.Instance);
        harness.Thumbnails = thumbnails;
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        var hair = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.FileName.Contains("Hair", StringComparison.Ordinal));
        shell.Library.Click(hair, toggle: false, range: false);
        // The batch is held at its game check (on the thread pool), so the busy state can be drawn: the pill, the
        // dimmed card and the waiting details button.
        using var gate = new ManualResetEventSlim();
        harness.GameCheck = () => gate.Wait(TimeSpan.FromSeconds(10)) && false;
        shell.Library.DisableCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(30);
        var pill = Assert.Single(window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("activityPill"));
        Assert.True(pill.IsEffectivelyVisible);
        Assert.Single(window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("libraryCard") && b.Classes.Contains("busy"));
        Snapshot(window, "06-disabling");
        harness.GameCheck = () => false;
        gate.Set();
        await shell.LastOperation;
        Dispatcher.UIThread.RunJobs();
        await Task.WhenAll(shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Select(c => c.Loading));
        await shell.Details.Loading;
        Dispatcher.UIThread.RunJobs();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("DISABLED", texts);
        Assert.Contains("● Undo available: “Disabled simsTrouble_WavyBob_Hair.package”", texts);
        Assert.Contains("Enable", texts); // the details button flipped
        Assert.Contains(texts, t => t?.StartsWith("Your mods changed.", StringComparison.Ordinal) == true);
        Snapshot(window, "06-disabled");

        shell.Sidebar.Pages[0].SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var history = window.GetVisualDescendants().OfType<HistoryView>().Single();
        Assert.True(history.IsEffectivelyVisible);
        Assert.Contains("Disabled simsTrouble_WavyBob_Hair.package",
            history.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Snapshot(window, "07-history");
        window.Close();
    });

    [Fact]
    public Task DuplicatesPage_ShowsExactCopiesAndVersions_InPlaceOfTheDetails() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var cardigan = TestKit.PackageBuilder.NextInstance();
        await new TestKit.PackageBuilder().AddCasPart(bodyType: 6, instance: cardigan, thumbnail: TestKit.TestImages.Png(64, 64, 200, 120, 90))
            .SaveAsync(Path.Combine(harness.Game.Mods, @"CAS\luxeAtelier_KnitCardigan.package"));
        await new TestKit.PackageBuilder().AddCasPart(bodyType: 7, instance: cardigan, thumbnail: TestKit.TestImages.Png(64, 64, 210, 130, 95))
            .SaveAsync(Path.Combine(harness.Game.Mods, @"CAS\luxeAtelier_KnitCardigan_v2.package"));
        File.SetLastWriteTimeUtc(Path.Combine(harness.Game.Mods, @"CAS\luxeAtelier_KnitCardigan.package"), DateTime.UtcNow.AddDays(-90));
        using var thumbnails = new ThumbnailCache(new ThumbnailStore(harness.Combine("thumbs")), NullLogger<ThumbnailCache>.Instance);
        harness.Thumbnails = thumbnails;
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Duplicates).SelectCommand.Execute(null);
        await Task.Delay(200); // thumbnails decode on the thread pool
        Dispatcher.UIThread.RunJobs();

        var page = window.GetVisualDescendants().OfType<DuplicatesView>().Single();
        Assert.True(page.IsEffectivelyVisible);
        Assert.False(window.GetVisualDescendants().OfType<DetailsView>().Single().IsEffectivelyVisible);
        var texts = page.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("EXACT COPIES", texts);
        Assert.Contains("SAME ITEM, DIFFERENT VERSION", texts);
        Assert.Contains("→ TRASH", texts);
        Assert.Contains("UNDECIDED", texts);
        Assert.Contains("Trash 1 extra copy", page.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Snapshot(window, "14-duplicates");

        page.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "KeepRuleButton").Flyout?.ShowAt(page);
        Dispatcher.UIThread.RunJobs();
        Snapshot(window, "15-duplicates-keep-rule");
        window.Close();
    });

    [Fact]
    public Task ProblemsPage_ShowsACardPerKind_AndFixAllAsksFirst() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await ProblemsShellTests.AddProblemsAsync(harness);
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Problems).SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var page = window.GetVisualDescendants().OfType<ProblemsView>().Single();
        Assert.True(page.IsEffectivelyVisible);
        Assert.False(window.GetVisualDescendants().OfType<DetailsView>().Single().IsEffectivelyVisible);
        var texts = page.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Script mods too deep", texts);
        Assert.Contains("Resource conflicts", texts);
        Assert.Contains("neon_set01 ↔ neon_set02", texts);
        Snapshot(window, "16-problems");

        shell.Problems.Cards[0].PrimaryCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var confirm = window.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen).Child;
        Assert.NotNull(confirm);
        Assert.Contains("Move 2 files", confirm.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Snapshot(window, "17-problems-fix-all");
        window.Close();
    });

    [Fact]
    public Task MergeDialog_AndTheMergedPage_Render() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        shell.Library.SelectAllCommand.Execute(null);
        shell.Library.MergeCommand.Execute(null);
        await shell.LastOperation;
        Dispatcher.UIThread.RunJobs();
        var dialogView = window.GetVisualDescendants().OfType<MergeDialogView>().Single();
        var texts = dialogView.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Merge into one package", texts);
        Assert.Contains("Merge 2 files", dialogView.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Snapshot(window, "18-merge-dialog");

        var dialog = Assert.IsType<MergeDialogViewModel>(shell.Overlay);
        await dialog.MergeCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var page = window.GetVisualDescendants().OfType<MergedView>().Single();
        Assert.True(page.IsEffectivelyVisible);
        shell.Merged.Rows[0].ToggleFilesCommand.Execute(null);
        shell.Merged.Rows[0].AskUnmergeCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("CC_merged.package", page.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Snapshot(window, "19-merged");
        window.Close();
    });
    [Fact]
    public Task Library_With12kItems_OnlyBuildsTheRowsOnScreen() => avalonia.RunAsync(async () =>
    {
        var items = Enumerable.Range(0, 12_000)
            .Select(i => TestItems.Item($@"CAS\Creator{i % 300:000}_Item{i}.package"))
            .ToList();
        var library = new LibraryViewModel(NSubstitute.Substitute.For<IThumbnailCache>(), NSubstitute.Substitute.For<ISystemShell>(), TimeProvider.System);
        var window = new Window { Width = 1100, Height = 800, Content = new LibraryView { DataContext = library } };
        window.Show();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        library.Load(items);
        Dispatcher.UIThread.RunJobs();
        var first = clock.ElapsedMilliseconds;

        var cardsOnScreen = window.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("libraryCard"));
        Assert.Equal(12_000, library.MatchCount);
        Assert.InRange(cardsOnScreen, 1, 60); // a screenful, not 12,000

        // Scrolling far down swaps the realized rows instead of adding more.
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.Offset = new Vector(0, scroller.Extent.Height / 2);
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(window.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("libraryCard")), 1, 60);

        // Not a pass/fail bound (machines differ); printed so a slowdown is visible in the test log. The second
        // load is the steady state (a rescan); the first also pays one-time JIT and template loading.
        clock.Restart();
        library.Load([.. items]);
        Dispatcher.UIThread.RunJobs();
        var reload = clock.ElapsedMilliseconds;
        clock.Restart();
        library.ShowScope(LibraryScope.ForCreator("Creator007", "CREATOR007"));
        Dispatcher.UIThread.RunJobs();
        Console.WriteLine($"12,000 items: first load {first} ms, reload {reload} ms, filter {clock.ElapsedMilliseconds} ms");
        window.Close();
        await Task.CompletedTask;
    });

    [Fact]
    public Task ScanProgress_BindsToItsViewModel() => avalonia.RunAsync(() =>
    {
        using var vm = new ScanProgressViewModel(@"D:\SimsSandbox\The Sims 4");
        vm.Report(new ScanProgress(3029, 1214, @"D:\SimsSandbox\The Sims 4\Mods\CAS\simsTrouble_WavyBob.package", EnumerationComplete: true));
        var window = new Window { Width = 760, Height = 420, Content = new ScanProgressView { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var bar = Assert.Single(window.GetVisualDescendants().OfType<ProgressBar>());
        Assert.False(bar.IsIndeterminate);
        Assert.Equal(vm.Percent, bar.Value, precision: 3);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == $"{1214:N0} of {3029:N0} files");
        Snapshot(window, "03-scan-progress");
        window.Close();
        return Task.CompletedTask;
    });

    private static readonly string[] ReviewSandboxFiles =
    [
        @"Peacemaker\[Peacemaker] Velvet Sofa.package", @"Peacemaker\[Peacemaker] Oak Table.package",
        @"PC-TS4-Armchair.package", @"PC-TS4-Pendant.package", @"PC-TS4-Lamp.package",
        @"iStudy\CreativeBook.package", @"iStudy\Desk.package", @"chair.package",
    ];

    [Fact]
    public Task CreatorReview_TicksUnconfirmedCreators_ForConfirmN() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        foreach (var name in ReviewSandboxFiles)
        {
            await new TestKit.PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, name));
        }

        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        await shell.OrganizeCommand.ExecuteAsync(null);
        var review = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay).Review;

        await review.Rows.Single(r => r.Name == "Peacemaker").ToggleConfirmCommand.ExecuteAsync(null);
        review.Rows.Single(r => r.Name == "simsTrouble").IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        var view = Assert.Single(window.GetVisualDescendants().OfType<CreatorReviewView>());
        var ticks = view.GetVisualDescendants().OfType<ToggleButton>()
            .Where(b => b.Classes.Contains("rowTick") && !b.Classes.Contains("clusterTick")).ToList(); // the Unknown panel's group cards have ticks too
        Assert.Equal(1, ticks.Count(b => b.IsEffectivelyVisible)); // the confirmed creator has none
        Assert.True(Assert.Single(ticks, b => b.IsEffectivelyVisible).IsChecked);
        var borders = view.GetVisualDescendants().OfType<Border>().ToList();
        Assert.Single(borders, b => b.Classes.Contains("reviewRow") && b.Classes.Contains("ticked"));
        Assert.Contains(borders, b => b.Classes.Contains("selBar") && b.IsEffectivelyVisible);
        Assert.Contains("✓ Confirm 1", view.GetLogicalDescendants().OfType<Button>().Select(b => b.Content as string));
        Assert.DoesNotContain(borders, b => b.Classes.Contains("busyVeil") && b.Classes.Contains("on"));
        Snapshot(window, "12-creator-ticks");
        window.Close();
    });

    [Fact]
    public Task CreatorReview_ShowsTheLoader_UntilTheFirstDetection() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await harness.CreateShell().StartAsync(); // creates the database
        var review = new CreatorReviewViewModel(harness.Creators, [], TimeProvider.System, NullLogger.Instance);
        var window = new Window { Content = new CreatorReviewView { DataContext = review }, Width = 1340, Height = 700 };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(30); // past the fade-in

        var veil = Assert.Single(window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("busyVeil"));
        Assert.True(veil.Classes.Contains("on") && veil.IsHitTestVisible);
        Assert.Contains("Looking for creators in 0 files…", window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        Snapshot(window, "13-creator-loader");

        await review.LoadAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.False(veil.Classes.Contains("on") || veil.IsHitTestVisible);
        window.Close();
    });

    [Fact]
    public Task OrganizeButton_OpensTheCreatorReview() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        foreach (var name in ReviewSandboxFiles)
        {
            await new TestKit.PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, name));
        }

        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        await shell.OrganizeCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        var review = Assert.Single(window.GetVisualDescendants().OfType<CreatorReviewView>());
        Assert.Equal(2, review.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("reviewRow")));
        Assert.Equal(2, review.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("cluster")));
        var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Peacemaker", texts);
        Assert.Contains("Folder", texts); // the site chip for a folder clue
        Snapshot(window, "06-creator-review");

        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.Review.ShowLooseFilesCommand.Execute(null); // loose files have their own tab in the Unknown panel
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("chair.package", window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        Snapshot(window, "06b-creator-review-loose");

        wizard.CloseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.GetVisualDescendants().OfType<CreatorReviewView>());
        window.Close();
    });

    [Fact]
    public Task CreatorReview_FilesPickerAndNotACreator() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        foreach (var name in ReviewSandboxFiles)
        {
            await new TestKit.PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, name));
        }

        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        await shell.OrganizeCommand.ExecuteAsync(null);
        var review = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay).Review;

        var simsTrouble = review.Rows.Single(r => r.Name == "simsTrouble");
        simsTrouble.ToggleFilesCommand.Execute(null);
        simsTrouble.VisibleFiles[0].IsSelected = true;
        review.ShowLooseFilesCommand.Execute(null);
        review.LooseFiles.Single(f => f.FileName == "chair.package").IsSelected = true;
        review.MoveSelectedCommand.Execute(null);
        review.Picker!.SearchText = "Bella"; // opened just above
        Dispatcher.UIThread.RunJobs();

        var view = Assert.Single(window.GetVisualDescendants().OfType<CreatorReviewView>());
        var borders = view.GetVisualDescendants().OfType<Border>().ToList();
        Assert.Contains(borders, b => b.Classes.Contains("fileLine") && b.IsEffectivelyVisible); // files open inline under their creator
        Assert.Contains(borders, b => b.Classes.Contains("selBar") && b.IsEffectivelyVisible);
        Assert.Contains(borders, b => b.Classes.Contains("panelBar") && b.IsEffectivelyVisible); // the Unknown panel's own bar, for its ticked files
        Assert.Single(borders, b => b.Classes.Contains("picker"));
        var texts = view.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("1 file ticked", texts); // the table's bar counts its own files; chair.package is the panel's
        Assert.Contains("New creator “Bella”", texts);
        Snapshot(window, "10-creator-move");

        await review.Picker.CreateCommand.ExecuteAsync(null);
        await review.Rows.Single(r => r.Name == "Peacemaker").NotACreatorCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        borders = [.. view.GetVisualDescendants().OfType<Border>()];
        Assert.Contains(borders, b => b.Classes.Contains("undoBar") && b.IsEffectivelyVisible);
        Assert.Single(borders, b => b.Classes.Contains("ign"));
        Assert.DoesNotContain(borders, b => b.Classes.Contains("picker"));
        Assert.Contains(review.Rows, r => r.Name == "Bella" && r.FilesText == "1");
        Snapshot(window, "11-creator-not-a-creator");
        window.Close();
    });

    [Fact]
    public Task OrganizePreview_ShowsTemplatesTreesAndApply() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        foreach (var name in ReviewSandboxFiles)
        {
            await new TestKit.PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, name));
        }

        await new TestKit.PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"more\sofa.package")); // a name conflict

        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);

        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        Dispatcher.UIThread.RunJobs();

        var preview = Assert.Single(window.GetVisualDescendants().OfType<OrganizePreviewView>());
        var buttons = preview.GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(4, buttons.Count(b => b.Classes.Contains("tpl"))); // the four built-in templates
        Assert.Single(buttons, b => b.Classes.Contains("tpl") && b.Classes.Contains("on"));
        Assert.Contains(buttons, b => b.Classes.Contains("treeRow") && b.Classes.Contains("mv"));
        Assert.Contains(buttons, b => b.Classes.Contains("treeRow") && b.Classes.Contains("out"));
        var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Create-a-Sim", texts);
        Assert.Contains("Peacemaker", texts); // a creator folder, under Build-Buy
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Content is string s && s.StartsWith("Apply organize · ", StringComparison.Ordinal));
        Snapshot(window, "07-organize-preview");

        var unneeded = preview.GetVisualDescendants().OfType<ToggleButton>()
            .Single(t => t.Classes.Contains("rule") && t.GetLogicalDescendants().OfType<TextBlock>().Any(b => b.Text?.StartsWith("Remove unneeded", StringComparison.Ordinal) == true));
        unneeded.IsChecked = true; // through the view, so the binding is tested too
        await wizard.Preview.Planning;
        Dispatcher.UIThread.RunJobs();
        Assert.True(wizard.Preview.RemoveUnneeded);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("to trash", StringComparison.Ordinal) == true && t.IsEffectivelyVisible);
        Snapshot(window, "07b-organize-remove-unneeded");
        unneeded.IsChecked = false;
        await wizard.Preview.Planning;
        Dispatcher.UIThread.RunJobs();

        wizard.Preview.ToggleReviewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(preview.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("treeRow") && b.Classes.Contains("cf"));
        Snapshot(window, "08-organize-conflicts");

        wizard.Preview.BackupFirst = false;
        wizard.ApplyPlanCommand.Execute(null);
        await wizard.Working;
        Dispatcher.UIThread.RunJobs();

        Assert.Single(window.GetVisualDescendants().OfType<OrganizeApplyView>());
        Assert.Contains("Your Mods folder is organized", window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        Snapshot(window, "09-organize-done");

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.GetVisualDescendants().OfType<OrganizeWizardView>());
        window.Close();
    });

    [Fact]
    public Task ViewLocator_MapsEveryOverlay() => avalonia.RunAsync(() =>
    {
        var locator = new ViewLocator();
        var firstRun = new FirstRunViewModel(NSubstitute.Substitute.For<Services.IDialogService>(), _ => Task.CompletedTask);
        using var scan = new ScanProgressViewModel("x");

        Assert.True(locator.Match(firstRun));
        Assert.False(locator.Match("not a view model"));
        Assert.IsType<FirstRunView>(locator.Build(firstRun));
        Assert.IsType<ScanProgressView>(locator.Build(scan));
        using var harness = new ShellHarness();
        var review = new CreatorReviewViewModel(harness.Creators, [], TimeProvider.System, NullLogger.Instance);
        var library = new LibraryInfo(1, harness.Game.Root, 5, 0, null);
        var backups = new BackupOptions(harness.BackupRoot);
        var preview = new OrganizePreviewViewModel(harness.Game, library, [], harness.Creators, backups, NullLogger.Instance);
        var watcher = new GameProcessWatcher(() => false);
        using var journal = new OperationJournal(harness.Operations, watcher, new JournalOptions(harness.TrashRoot), TimeProvider.System);
        var apply = new OrganizeApplyViewModel(journal, watcher, library, harness.Game, backups, TimeProvider.System, NullLogger.Instance, CancellationToken.None);
        Assert.IsType<OrganizeWizardView>(locator.Build(new OrganizeWizardViewModel(review, preview, apply)));
        Assert.IsType<CreatorReviewView>(locator.Build(review));
        Assert.IsType<OrganizePreviewView>(locator.Build(preview));
        Assert.IsType<OrganizeApplyView>(locator.Build(apply));
        return Task.CompletedTask;
    });


    [Fact]
    public Task Locks_ShowOnCards_FolderHeaders_TheSidebar_AndTheOrganizePreview() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        shell.Library.SetGroupByCommand.Execute(GroupBy.Folder);
        await shell.LockAsync(LockRequest.ForFolder(LockAction.LockFolder, "CAS"));
        var sofa = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.FileName == "sofa.package");
        shell.Library.Click(sofa, toggle: false, range: false);
        shell.Library.LockFilesCommand.Execute(null);
        await shell.LastOperation;
        var hair = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.FileName.Contains("Hair", StringComparison.Ordinal));
        shell.Library.Click(hair, toggle: false, range: false);
        Dispatcher.UIThread.RunJobs();

        var library = Assert.Single(window.GetVisualDescendants().OfType<LibraryView>());
        Assert.Equal(3, library.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("cardLock") && b.IsEffectivelyVisible));
        var lockButtons = library.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("lockBtn") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(2, lockButtons.Count); // "Unlock" on CAS, "Lock folder" on BB (Mods itself has none)
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Locked: Organize won't move these files" && t.IsEffectivelyVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("lockBox") && b.IsEffectivelyVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("lockNotice") && b.IsEffectivelyVisible);
        Snapshot(window, "20-locked-library");

        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        Dispatcher.UIThread.RunJobs();

        var preview = Assert.Single(window.GetVisualDescendants().OfType<OrganizePreviewView>());
        Assert.Contains(preview.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("lockStat") && b.IsEffectivelyVisible);
        Assert.Contains(preview.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("treeRow") && b.Classes.Contains("locked"));
        Snapshot(window, "21-locked-organize-preview");

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        window.Close();
    });

    [Fact]
    public Task TheCategoriesScreen_RenamesInPlace_AndShowsProblemsAndTheNotice() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        shell.Sidebar.Categories.Single(e => e.Label == "Hair").EditCommand.Execute(null);
        for (var wait = 0; shell.Overlay is not CategoriesViewModel && wait < 400; wait++)
        {
            await Task.Delay(5); // the names are read from the database first
            Dispatcher.UIThread.RunJobs();
        }

        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        screen.Rows.Single(r => r.Key == new Core.Categories.CategoryKey(Core.Classification.Category.CreateASim)).Name = "CAS";
        screen.Rows.Single(r => r.Key == new Core.Categories.CategoryKey(Core.Classification.Category.BuildBuy)).Name = "Build/Buy stuff";
        screen.Rows.Single(r => r.Key == new Core.Categories.CategoryKey(Core.Classification.Category.CreateASim, Core.Classification.CasSubcategory.Hair)).Name = "Tops";
        Dispatcher.UIThread.RunJobs();

        var view = Assert.Single(window.GetVisualDescendants().OfType<CategoriesView>());
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Another subcategory already uses the folder name “Tops”." && t.IsEffectivelyVisible);
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "was Create-a-Sim" && t.IsEffectivelyVisible);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("catNotice") && b.IsEffectivelyVisible); // not while a name has a problem
        Snapshot(window, "22-categories");

        screen.Rows.Single(r => r.Name == "Tops" && r.Key.Subcategory == Core.Classification.CasSubcategory.Hair).Name = "Hairstyles";
        var hairRow = screen.Rows.Single(r => r.Key.Subcategory == Core.Classification.CasSubcategory.Hair);
        hairRow.Folder = "CAS";
        hairRow.EditFolderCommand.Execute(null); // ⋯ → Folder…
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(view.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("catNotice") && b.IsEffectivelyVisible);
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Folder for Hairstyles" && t.IsEffectivelyVisible);
        Snapshot(window, "22b-categories-folder-popup");
        screen.CloseEditCommand.Execute(null);
        hairRow.RenameCommand.Execute(null); // ⋯ → Rename…
        screen.DraftName = "Tops";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Another subcategory already uses the folder name “Tops”." && t.IsEffectivelyVisible);
        Snapshot(window, "22c-categories-rename-popup");
        screen.CloseEditCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        await screen.SaveCommand.ExecuteAsync(null);
        await shell.OpenCategoriesCommand.ExecutionTask!;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Hairstyles");
        shell.Library.SetGroupByCommand.Execute(GroupBy.Folder);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Hairstyles folder" && t.IsEffectivelyVisible);
        Snapshot(window, "23-categories-renamed-library");
        window.Close();
    });
    [Fact]
    public Task YourOwnCategories_ThePicker_TheLibrary_AndTheScreen() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        // "Move to category…" with a new name.
        var sofa = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.FileName == "sofa.package");
        shell.Library.Click(sofa, toggle: false, range: false);
        shell.Library.MoveToCategoryCommand.Execute(null);
        shell.Library.CategoryPicker!.SearchText = "Holiday";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "New category “Holiday”" && t.IsEffectivelyVisible);
        Snapshot(window, "24-move-to-category");
        await shell.Library.CategoryPicker.SubmitCommand.ExecuteAsync(null);
        await shell.LastOperation;
        shell.Details.Show([shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Single(c => c.Item.FileName == "sofa.package").Item]);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Detected: Build/Buy" && t.IsEffectivelyVisible);
        Snapshot(window, "25-assigned-library");

        // The screen: the new category with its "yours" tag, the form for another, then the delete box.
        shell.Sidebar.ManageCategoriesCommand.Execute(null);
        for (var wait = 0; shell.Overlay is not CategoriesViewModel && wait < 400; wait++)
        {
            await Task.Delay(5);
            Dispatcher.UIThread.RunJobs();
        }

        var screen = Assert.IsType<CategoriesViewModel>(shell.Overlay);
        screen.AddNewCommand.Execute(null);
        screen.NewName = "Long hair";
        screen.NewParent = screen.ParentChoices.Single(p => p.Key == new Core.Categories.CategoryKey(Core.Classification.Category.CreateASim));
        Dispatcher.UIThread.RunJobs();
        var view = Assert.Single(window.GetVisualDescendants().OfType<CategoriesView>());
        view.FindControl<ScrollViewer>("RowsScroller")?.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "yours" && t.IsEffectivelyVisible);
        Snapshot(window, "26-categories-new");

        screen.CreateCommand.Execute(null);
        screen.Rows.Single(r => r.Name == "Holiday").DeleteCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Delete “Holiday”?" && t.IsEffectivelyVisible);
        Snapshot(window, "27-categories-delete");
        screen.CancelCommand.Execute(null);
        window.Close();
    });

    private static void Snapshot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SMM_SNAPSHOT_DIR") is not { Length: > 0 } folder)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
