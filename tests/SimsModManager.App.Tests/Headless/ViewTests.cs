using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging.Abstractions;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.App.Views;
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
        shell.Library.DisableCommand.Execute(null);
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
        return Task.CompletedTask;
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
