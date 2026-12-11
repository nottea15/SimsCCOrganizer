using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Tests;

/// <summary>
/// Lock and unlock through the shell, on a real scanned sandbox (CAS\simsTrouble_WavyBob_Hair, CAS\simsTrouble_Top,
/// "top copy", BB\sofa) and a real DB: the library, the details pane, the Locked list and the organize preview.
/// </summary>
public sealed class LockingTests
{
    private const string Hair = @"CAS\simsTrouble_WavyBob_Hair.package";
    private const string Top = @"CAS\simsTrouble_Top.package";

    [Fact]
    public async Task LockingFiles_ShowsTheLock_CountsThem_AndUndoUnlocks()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, Hair, Top);
        Assert.Equal("Lock 2 files", shell.Library.LockMenuText);
        Assert.False(shell.Library.UnlockFilesCommand.CanExecute(null));

        shell.Library.LockFilesCommand.Execute(null);
        await shell.LastOperation;

        Assert.Null(shell.Problem);
        var locked = Cards(shell).Where(c => c.Item.File.RelativePath is Hair or Top).ToList();
        Assert.All(locked, c => Assert.True(c.IsLocked));
        Assert.All(locked, c => Assert.Equal("Locked. Organize won't move this file.", c.LockTip));
        Assert.DoesNotContain(Cards(shell).Except(locked), c => c.IsLocked);
        Assert.Equal(2, Locked(shell).Count);
        Assert.Equal("Locked 2 files. Organize won't move them.", shell.Library.Notice);
        Assert.False(shell.Library.LockFilesCommand.CanExecute(null));
        Assert.Equal("Unlock 2 files", shell.Library.UnlockMenuText);

        await shell.Library.UndoNoticeCommand.ExecuteAsync(null);
        await shell.LastOperation;

        Assert.DoesNotContain(Cards(shell), c => c.IsLocked);
        Assert.Equal(0, Locked(shell).Count);
        Assert.Null(shell.Library.Notice); // the undo offers no undo of its own
        Assert.Empty((await harness.Locks.GetAsync(shell.CurrentLibrary!.Id)).FileIds);
    }

    [Fact]
    public async Task AFolderHeader_LocksItsFolder_AndTheDetailsPaneUnlocksIt()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        shell.Library.SetGroupByCommand.Execute(GroupBy.Folder);
        var cas = Header(shell, "CAS");
        Assert.True(cas.CanLockFolder);
        Assert.False(Header(shell, "").CanLockFolder); // Mods itself can't be locked

        shell.Library.LockFolderCommand.Execute(cas);
        await shell.LastOperation;

        cas = Header(shell, "CAS");
        Assert.True(cas.IsFolderLocked);
        Assert.False(cas.CanLockFolder);
        Assert.Equal("Locked: Organize won't move these files", cas.LockHint);
        Assert.Equal("Unlock: Organize may move these 2 files again.", cas.UnlockFolderTip);
        Assert.Equal("Locked “CAS”. Organize won't move anything in it.", shell.Library.Notice);
        Select(shell, Hair);
        Assert.Equal("Locked with its folder “CAS”. Organize won't move it.", Cards(shell).Single(c => c.Item.File.RelativePath == Hair).LockTip);
        Assert.True(shell.Library.IsSelectionLockedWithFolder);
        Assert.False(shell.Library.LockFilesCommand.CanExecute(null)); // it's locked already, by the folder
        Assert.True(shell.Details.IsLocked);
        Assert.Equal("Locked with its folder “CAS”: Organize won't move it.", shell.Details.LockText);
        Assert.Equal("Unlock the folder", shell.Details.UnlockText);

        shell.Details.UnlockCommand.Execute(null);
        await shell.LastOperation;

        Assert.False(Header(shell, "CAS").IsFolderLocked);
        Assert.False(shell.Details.IsLocked);
        Assert.Equal("Unlocked “CAS”.", shell.Library.Notice);
    }

    [Fact]
    public async Task TheLockedList_ShowsLockedFiles_AndAMissingFolder_UntilItIsForgotten()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await harness.Locks.LockFolderAsync(shell.CurrentLibrary!.Id, "Old Poses", DateTime.UtcNow); // never on disk
        Select(shell, @"BB\sofa.package");
        shell.Library.LockFilesCommand.Execute(null);
        await shell.LastOperation;

        Locked(shell).SelectCommand.Execute(null);

        Assert.Equal(ScopeKind.Locked, shell.Library.Scope.Kind);
        Assert.Equal([@"BB\sofa.package"], Cards(shell).Select(c => c.Item.File.RelativePath));
        Assert.Equal(["Old Poses"], shell.Library.MissingLockedFolders);
        Assert.True(shell.Library.ShowsMissingLocks);

        shell.Library.ForgetLockedFolderCommand.Execute("Old Poses");
        await shell.LastOperation;

        Assert.Empty(shell.Library.MissingLockedFolders);
        Assert.False(shell.Library.ShowsMissingLocks);
        Assert.Empty((await harness.Locks.GetAsync(shell.CurrentLibrary.Id)).Folders);
    }

    [Fact]
    public async Task TheOrganizePreview_LeavesLockedFilesWhereTheyAre_AndLocksFromTheBeforeTree()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        await shell.LockAsync(LockRequest.ForFolder(LockAction.LockFolder, "CAS"));

        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        var preview = wizard.Preview;

        Assert.Equal("4 files · 2 locked · nothing changes until you press Apply", wizard.Subtitle);
        Assert.Equal((2, "locked · 1 folder"), (preview.LockedCount, preview.LockedDetail));
        Assert.Equal("2", preview.MoveCountText);
        var casRow = preview.Before.Rows.Single(r => r.Name == "CAS");
        Assert.True(casRow.IsLocked);
        Assert.Equal("locked · 2", casRow.Meta);
        Assert.True(casRow.IsUnlock); // the folder the user locked offers Unlock
        Assert.All(preview.Before.Rows.Where(r => r.Name.StartsWith("simsTrouble", StringComparison.Ordinal)), r => Assert.Equal("locked", r.Meta));
        Assert.All(preview.Before.Rows.Where(r => r.Name.StartsWith("simsTrouble", StringComparison.Ordinal)), r => Assert.False(r.HasLockButton)); // locked with their folder
        Assert.Contains(preview.After.Rows, r => r.Name == "CAS" && r.IsLocked);

        var topCopy = preview.Before.Rows.Single(r => r.Name == "top copy.package");
        Assert.True(topCopy.HasLockButton);
        Assert.False(topCopy.IsUnlock);
        topCopy.LockCommand!.Execute(null);
        await preview.Planning;

        Assert.Equal("1", preview.MoveCountText);
        Assert.Equal((3, "locked · 1 folder, 1 file"), (preview.LockedCount, preview.LockedDetail));
        Assert.True(preview.Before.Rows.Single(r => r.Name == "top copy.package").IsLocked);
        Assert.Single((await harness.Locks.GetAsync(shell.CurrentLibrary!.Id)).FileIds); // saved for good, not just this run

        // Unlock from the same tree: first the file, then the folder.
        preview.Before.Rows.Single(r => r.Name == "top copy.package").LockCommand!.Execute(null);
        await preview.Planning;
        Assert.False(preview.Before.Rows.Single(r => r.Name == "top copy.package").IsLocked);
        preview.Before.Rows.Single(r => r.Name == "CAS").LockCommand!.Execute(null);
        await preview.Planning;

        Assert.Equal((0, "4"), (preview.LockedCount, preview.MoveCountText));
        Assert.True((await harness.Locks.GetAsync(shell.CurrentLibrary.Id)).IsEmpty);
        Assert.False(preview.Before.Rows.Single(r => r.Name == "CAS").IsUnlock);
    }

    [Fact]
    public async Task Organize_ReadsTheSavedLocks_NotTheShellsCopy()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        // Saved behind the shell's back: like a lock whose reload an older, slower reload overtook.
        await harness.Locks.LockFolderAsync(shell.CurrentLibrary!.Id, "CAS", DateTime.UtcNow);

        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;

        Assert.Equal(2, wizard.Preview.LockedCount);
        Assert.DoesNotContain(wizard.Preview.Plan!.Moves, m => m.From.Contains(@"\CAS\", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ALockSavedDuringAReload_IsNotUndoneByIt()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        Select(shell, @"BB\sofa.package");

        shell.Library.DisableCommand.Execute(null); // the batch ends by reloading the library
        var disabling = shell.LastOperation;
        await shell.LockAsync(LockRequest.ForFolder(LockAction.LockFolder, "CAS"));
        await disabling;
        await shell.LastOperation;

        Assert.All(Cards(shell).Where(c => c.Item.File.RelativePath is Hair or Top), c => Assert.True(c.IsLocked));
        Assert.Equal(2, Locked(shell).Count);
    }

    [Fact]
    public async Task WhileALockFromTheTreeIsSaved_ApplyWaits()
    {
        using var harness = new ShellHarness();
        var shell = await StartAsync(harness);
        var library = shell.CurrentLibrary!;
        var files = await harness.Files.ListAsync(library.Id);
        var saved = new TaskCompletionSource<Core.Locking.LockSet>();
        var preview = new OrganizePreviewViewModel(harness.Game, library, files, harness.Creators, new Core.Backups.BackupOptions(harness.BackupRoot), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
        {
            RequestLock = _ => saved.Task,
        };
        await preview.LoadAsync();
        Assert.True(preview.CanApply);

        preview.Before.Rows.Single(r => r.Name == "top copy.package").LockCommand!.Execute(null);

        Assert.False(preview.CanApply); // the old plan still moves "top copy"
        var topCopy = files.Single(f => f.RelativePath == "top copy.package").Id;
        saved.SetResult(new Core.Locking.LockSet([], [topCopy]));
        await preview.Planning;
        Assert.True(preview.CanApply);
        Assert.DoesNotContain(preview.Plan!.Moves, m => m.From.EndsWith("top copy.package", StringComparison.Ordinal));
    }
    private static NavEntry Locked(MainWindowViewModel shell) => shell.Sidebar.Statuses.Single(e => e.Scope == LibraryScope.Locked);

    private static GroupHeaderRow Header(MainWindowViewModel shell, string folder) =>
        shell.Library.Rows.OfType<GroupHeaderRow>().Single(h => h.Title == (folder.Length == 0 ? "Mods" : @"Mods\" + folder));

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
