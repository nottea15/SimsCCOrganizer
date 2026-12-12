using Microsoft.Data.Sqlite;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Tests;

/// <summary>
/// Disable, enable, delete, undo, History and crash recovery through the shell, on a real scanned sandbox with a
/// real journal (its trash in the temp folder). Only the game check is faked.
/// </summary>
public sealed class OperationsShellTests
{
    private const string Hair = @"CAS\simsTrouble_WavyBob_Hair.package";
    private const string Top = @"CAS\simsTrouble_Top.package";

    [Fact]
    public async Task DisableSelection_MovesTheFiles_ShowsThemDisabled_AndUndoPutsThemBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair, Top);

        shell.Library.DisableCommand.Execute(null);
        await shell.LastOperation;

        Assert.Null(shell.Problem);
        Assert.True(File.Exists(Path.Combine(harness.Game.ModsDisabled, Hair)));
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
        Assert.All(Cards(shell).Where(c => c.Item.File.RelativePath is Hair or Top), c => Assert.True(c.IsDisabled));
        Assert.Equal(("Disabled", 2), (shell.Sidebar.Statuses[2].Label, shell.Sidebar.Statuses[2].Count));
        Assert.Equal(2, shell.Library.SelectedItems.Count); // same files, same ids: the selection survives the reload
        Assert.Equal("Undo available: “Disabled 2 items”", shell.UndoText);

        shell.UndoLastCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
        Assert.False(Directory.Exists(harness.Game.ModsDisabled));
        Assert.DoesNotContain(Cards(shell), c => c.IsDisabled);
        Assert.False(shell.HasUndo); // the newest batch is the undo itself, which can't be undone
    }

    [Fact]
    public async Task WhileABatchRuns_ItsCardsDim_ThePillCounts_AndTheDetailsButtonWaits()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair, Top);
        var changing = new List<string>();
        var cards = Cards(shell);
        foreach (var card in cards)
        {
            card.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CardViewModel.IsChanging) && card.IsChanging)
                {
                    changing.Add(card.Item.File.RelativePath);
                }
            };
        }

        shell.Library.DisableCommand.Execute(null);
        Assert.Equal("Waiting for “Disabling” to finish", shell.Details.ToggleDisabledTip);
        Assert.False(shell.Details.ToggleDisabledCommand.CanExecute(null));
        Assert.False(shell.Details.TrashCommand.CanExecute(null)); // Delete waits too
        Assert.Equal("Disabling…", shell.WorkingText); // before any report: the percentage comes from progress reports,
        // which in tests run on the thread pool in no fixed order, so only the start and the end are checked here
        await shell.LastOperation;

        Assert.Equal(new[] { Hair, Top }.Order(StringComparer.Ordinal), changing.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Cards(shell), c => c.IsChanging);
        Assert.Null(shell.Details.WaitingFor);
        Assert.False(shell.IsWorking);
    }

    [Fact]
    public async Task DetailsButton_EnablesADisabledFile()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair);
        shell.Details.ToggleDisabledCommand.Execute(null);
        await shell.LastOperation;
        Assert.Null(shell.Problem);
        Assert.True(File.Exists(Path.Combine(harness.Game.ModsDisabled, Hair)));
        Assert.Equal("Enable", shell.Details.ToggleDisabledText);
        Assert.True(shell.Details.IsDisabled);

        shell.Details.ToggleDisabledCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
        Assert.Equal("Disable", shell.Details.ToggleDisabledText);
    }

    [Fact]
    public async Task DetailsDelete_TrashesOnlyTheShownFile_AndUndoBringsItBack()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair);

        shell.Details.TrashCommand.Execute(null);
        await shell.LastOperation;

        Assert.Null(shell.Problem);
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Top)));
        Assert.Single(Directory.GetFiles(harness.TrashRoot, "simsTrouble_WavyBob_Hair.package", SearchOption.AllDirectories));
        Assert.DoesNotContain(Cards(shell), c => c.Item.File.RelativePath == Hair);

        shell.UndoLastCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
    }

    [Fact]
    public async Task WhileTheGameRuns_NothingMoves_AndTheBannerSaysWhy()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair);
        harness.GameCheck = () => true;

        shell.Library.DisableCommand.Execute(null);
        await shell.LastOperation;

        Assert.Contains("Sims 4 is running", shell.Problem, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
        Assert.False(shell.HasUndo);
        Assert.False(shell.IsWorking);
    }

    [Fact]
    public async Task Delete_MovesToTheTrash_ThenOffersToClearTheGamesThumbnailCache()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await File.WriteAllTextAsync(harness.Game.LocalThumbCache, "stale thumbnails");
        Select(shell, @"BB\sofa.package");
        Assert.Single(shell.Library.SelectedItems);

        shell.Library.TrashCommand.Execute(null);
        await shell.LastOperation;
        Assert.Null(shell.Problem);

        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, @"BB\sofa.package")));
        Assert.Single(Directory.GetFiles(harness.TrashRoot, "sofa.package", SearchOption.AllDirectories));
        Assert.DoesNotContain(Cards(shell), c => c.Item.FileName == "sofa.package");
        Assert.True(shell.OfferThumbnailCacheClear);

        shell.ClearThumbnailCacheCommand.Execute(null);
        await shell.LastOperation;

        Assert.False(File.Exists(harness.Game.LocalThumbCache));
        Assert.False(shell.OfferThumbnailCacheClear);
        Assert.Equal("Undo available: “Cleared the game's thumbnail cache”", shell.UndoText);
    }

    [Fact]
    public async Task InterruptedBatch_ShowsTheRecoveryBanner_AfterARestart_AndRollBackClearsIt()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair);
        shell.Library.DisableCommand.Execute(null);
        await shell.LastOperation;

        // As if the app had died while running it.
        await using (var connection = new SqliteConnection($"Data Source={harness.Database.FilePath}"))
        {
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE operations SET status = 'Running', finished_utc = NULL";
            await command.ExecuteNonQueryAsync();
        }

        var restarted = harness.CreateShell();
        await restarted.StartAsync();

        Assert.True(restarted.HasAttention);
        Assert.Contains("was interrupted", restarted.AttentionText, StringComparison.Ordinal);
        Assert.Equal("Resume", restarted.AttentionResumeText);
        Assert.False(restarted.HasUndo);

        restarted.RollBackAttentionCommand.Execute(null);
        await restarted.LastOperation;

        Assert.False(restarted.HasAttention);
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, Hair)));
        Assert.Equal("Rolled back", Assert.Single(restarted.History.Entries).StatusText);
    }

    [Fact]
    public async Task HistoryRow_OpensThePage_ListsBatches_AndUndoesOne()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair);
        shell.Library.DisableCommand.Execute(null);
        await shell.LastOperation;

        shell.Sidebar.Pages[0].SelectCommand.Execute(null);

        Assert.True(shell.ShowHistory);
        var entry = Assert.Single(shell.History.Entries);
        Assert.Equal("Disabled simsTrouble_WavyBob_Hair.package", entry.Description);
        Assert.Equal(("Done", "1 file", true), (entry.StatusText, entry.FilesText, entry.CanUndo));

        entry.UndoCommand.Execute(null);
        await shell.LastOperation;

        Assert.Equal(["Undo: Disabled simsTrouble_WavyBob_Hair.package", "Disabled simsTrouble_WavyBob_Hair.package"],
            shell.History.Entries.Select(e => e.Description));
        Assert.Equal("Undone", shell.History.Entries[1].StatusText);
        Assert.True(shell.ShowHistory, "the page stays open after an undo");

        shell.Sidebar.Top[0].SelectCommand.Execute(null);
        Assert.False(shell.ShowHistory);
    }

    private static List<CardViewModel> Cards(MainWindowViewModel shell) =>
        [.. shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards)];

    private static void Select(MainWindowViewModel shell, params string[] relativePaths)
    {
        var first = true;
        foreach (var card in Cards(shell).Where(c => relativePaths.Contains(c.Item.File.RelativePath)))
        {
            shell.Library.Click(card, toggle: !first, range: false);
            first = false;
        }
    }

    private static async Task<MainWindowViewModel> StartAsync(ShellHarness harness)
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
