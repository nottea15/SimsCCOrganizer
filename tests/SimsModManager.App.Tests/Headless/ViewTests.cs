using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SimsModManager.App.ViewModels;
using SimsModManager.App.Views;
using SimsModManager.Core.Scanning;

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
        Assert.Contains("3 files", texts);
        Assert.Contains("Game not running", texts);
        Snapshot(window, "02-shell");
        window.Close();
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
