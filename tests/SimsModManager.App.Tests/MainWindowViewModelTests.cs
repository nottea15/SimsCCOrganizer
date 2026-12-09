using SimsModManager.App.ViewModels;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public async Task FirstStart_ShowsFirstRun_PrefilledWithTheDefaultFolder()
    {
        using var harness = new ShellHarness();
        harness.DefaultGameFolder = harness.Game;
        var shell = harness.CreateShell();

        await shell.StartAsync();

        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        Assert.Equal(harness.Game.Root, firstRun.FolderPath);
        Assert.False(shell.HasLibrary);
        Assert.False(shell.RescanCommand.CanExecute(null));
    }

    [Fact]
    public async Task FirstRunScan_ShowsTheLibrary_AndTheNextStartSkipsFirstRun()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        await shell.StartAsync();

        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Mods; // picking the Mods folder itself is fine too
        await firstRun.ScanCommand.ExecuteAsync(null);

        Assert.Null(shell.Overlay);
        Assert.Equal(harness.Game.Root, shell.CurrentLibrary?.RootPath);
        Assert.Equal(4, shell.FileCount);
        Assert.Equal("4 files", shell.FilesText);
        Assert.StartsWith("Last scan today", shell.LastScanText, StringComparison.Ordinal);
        Assert.True(shell.RescanCommand.CanExecute(null));

        var restarted = harness.CreateShell();
        await restarted.StartAsync();

        Assert.Null(restarted.Overlay);
        Assert.Equal(4, restarted.FileCount);
    }

    [Fact]
    public async Task Rescan_PicksUpNewFiles()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = await StartWithLibraryAsync(harness);

        await new PackageBuilder().AddCasPart(bodyType: 8).SaveAsync(Path.Combine(harness.Game.Mods, "shoes.package"));
        await shell.RescanCommand.ExecuteAsync(null);

        Assert.Equal(5, shell.FileCount);
        Assert.Null(shell.Overlay);
    }

    [Fact]
    public async Task CancelledFirstScan_ReturnsToFirstRun_WithTheSameFolder()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;

        // The overlay switches to progress before the scan's first await, so it can be cancelled right away.
        var scanning = firstRun.ScanCommand.ExecuteAsync(null);
        var progress = Assert.IsType<ScanProgressViewModel>(shell.Overlay);
        progress.CancelCommand.Execute(null);
        await scanning;

        var again = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        Assert.Equal(harness.Game.Root, again.FolderPath);
        Assert.Contains("cancelled", again.Notice, StringComparison.Ordinal);
        Assert.Null(shell.CurrentLibrary);
    }

    [Fact]
    public async Task NeverScannedLibrary_IsOfferedAgain_OnTheNextStart()
    {
        // A scan cancelled after it registered the library leaves a row with no scan time.
        using var harness = new ShellHarness();
        harness.DefaultGameFolder = new Core.Game.GamePaths(harness.Combine("Somewhere else"));
        await harness.Database.InitializeAsync();
        await harness.Libraries.GetOrCreateAsync(harness.Game.Root);
        var shell = harness.CreateShell();

        await shell.StartAsync();

        Assert.Equal(harness.Game.Root, Assert.IsType<FirstRunViewModel>(shell.Overlay).FolderPath);
    }

    [Fact]
    public void Dispose_CanBeCalledTwice()
    {
        using var harness = new ShellHarness();
        var shell = harness.CreateShell();
        shell.Dispose();
        shell.Dispose();
    }

    [Fact]
    public async Task FailedRescan_KeepsTheLibrary_AndShowsTheProblem()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = await StartWithLibraryAsync(harness);

        Directory.Delete(harness.Game.Mods, recursive: true);
        await shell.RescanCommand.ExecuteAsync(null);

        Assert.Null(shell.Overlay);
        Assert.Equal(4, shell.FileCount);
        Assert.True(shell.HasProblem);
        Assert.Contains("scan failed", shell.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnusableDatabase_ShowsTheProblem_InsteadOfThrowing()
    {
        // A folder where the database file should be: SQLite can't open it.
        using var harness = new ShellHarness();
        var folderInTheWay = harness.Combine("blocked.db");
        Directory.CreateDirectory(folderInTheWay);
        using var blocked = new ShellHarness(folderInTheWay);
        var shell = blocked.CreateShell();

        await shell.StartAsync();

        Assert.True(shell.HasProblem);
        Assert.Null(shell.Overlay);
    }

    [Fact]
    public async Task GameStatus_FollowsTheProcessCheck()
    {
        using var harness = new ShellHarness { GameCheck = () => true };
        var shell = harness.CreateShell();
        Assert.Equal(GameState.Checking, shell.GameState);
        Assert.Equal("Checking for the game…", shell.GameStatusText);

        await shell.StartAsync();
        await WhenAsync(shell, () => shell.GameState == GameState.Running);

        Assert.True(shell.IsGameRunningWarning);
        Assert.Equal("Sims 4 is running", shell.GameStatusText);
    }

    [Fact]
    public async Task FailedGameCheck_IsNeverShownAsSafe_AndRecovers()
    {
        // First check fails, later ones succeed: the pill must show "unknown" (amber), then follow the game again.
        var calls = 0;
        using var harness = new ShellHarness
        {
            GameCheck = () => Interlocked.Increment(ref calls) == 1 ? throw new InvalidOperationException("no process list") : false,
        };
        var shell = harness.CreateShell();
        var seen = new List<(GameState State, bool Warning, string Text)>();
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.GameState))
            {
                seen.Add((shell.GameState, shell.IsGameRunningWarning, shell.GameStatusText));
            }
        };

        await shell.StartAsync();
        await WhenAsync(shell, () => shell.GameState == GameState.NotRunning);

        Assert.Equal(
            [(GameState.Unknown, true, "Couldn't check for the game"), (GameState.NotRunning, false, "Game not running")],
            seen);
    }

    [Fact]
    public async Task CancelledRescan_KeepsTheLibrary_WithoutAProblem()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = await StartWithLibraryAsync(harness);

        var rescanning = shell.RescanCommand.ExecuteAsync(null);
        Assert.IsType<ScanProgressViewModel>(shell.Overlay).CancelCommand.Execute(null);
        await rescanning;

        Assert.Null(shell.Overlay);
        Assert.Equal(4, shell.FileCount);
        Assert.False(shell.HasProblem);
    }

    [Fact]
    public async Task ClosingDuringTheFirstScan_ShowsNothingNew()
    {
        // The window closed mid-scan: no first-run screen and no error should appear on the way out.
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;

        var scanning = firstRun.ScanCommand.ExecuteAsync(null);
        shell.Dispose();
        await scanning;

        Assert.IsType<ScanProgressViewModel>(shell.Overlay);
        Assert.False(shell.HasProblem);
        Assert.Null(shell.CurrentLibrary);
    }

    [Fact]
    public async Task Dispose_StopsTheGameCheck()
    {
        using var harness = new ShellHarness();
        var shell = harness.CreateShell();
        await shell.StartAsync();

        shell.Dispose();

        await shell.GameWatch.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task<MainWindowViewModel> StartWithLibraryAsync(ShellHarness harness)
    {
        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        Assert.Equal(4, shell.FileCount);
        return shell;
    }

    /// <summary>
    /// Completes when <paramref name="condition"/> holds, re-checked on every PropertyChanged: no sleeping or
    /// polling. The timeout is only a safety net so a broken test fails instead of hanging.
    /// </summary>
    private static async Task WhenAsync(MainWindowViewModel shell, Func<bool> condition)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (condition())
            {
                reached.TrySetResult();
            }
        }

        shell.PropertyChanged += Check;
        try
        {
            Check(null, new(null));
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            shell.PropertyChanged -= Check;
        }
    }
}
