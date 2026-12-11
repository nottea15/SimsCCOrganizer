using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.App.Services;
using SimsModManager.Core;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Data;
using SimsModManager.Core.Duplicates;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Merging;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The shell: top bar, status bar, and the overlay (first run, scan progress) on top of the three panes.
/// On start it opens the most recently scanned library, or shows the first-run screen if there is none.
/// File operations (disable, enable, delete, undo, History) are in MainWindowViewModel.Operations.cs.
/// </summary>
public sealed partial class MainWindowViewModel(
    Database database,
    LibraryRepository libraries,
    FileRepository files,
    LibraryIndexer indexer,
    OperationJournal journal,
    OperationRepository operations,
    CreatorRepository creators,
    BackupOptions backups,
    GameProcessWatcher game,
    IDialogService dialogs,
    Func<GamePaths?> findDefaultGameFolder,
    SidebarViewModel sidebar,
    LibraryViewModel library,
    DetailsViewModel details,
    HistoryViewModel history,
    DuplicatesViewModel duplicates,
    ProblemsViewModel problems,
    ProblemRepository problemRepository,
    MergedViewModel merged,
    MergeRepository mergeRepository,
    LockRepository lockRepository,
    CategoryRepository categoryRepository,
    Merger merger,
    Unmerger unmerger,
    TimeProvider time,
    ILogger<MainWindowViewModel> logger) : ViewModelBase, IDisposable
{
    /// <summary>How often the game check runs. Listing processes is cheap; a few seconds feels live enough.
    /// Tests shorten it.</summary>
    internal TimeSpan GamePollInterval { get; init; } = TimeSpan.FromSeconds(3);

    // Cancelled by Dispose but never disposed itself: it has no timer, so there's nothing to release, and its
    // Token must stay readable for continuations that run after the window closed.
    private readonly CancellationTokenSource _lifetime = new();
    private Task _gameWatch = Task.CompletedTask;

    public string Title { get; } = ProductInfo.Name;

    public SidebarViewModel Sidebar { get; } = sidebar;
    public LibraryViewModel Library { get; } = library;
    public DetailsViewModel Details { get; } = details;
    public HistoryViewModel History { get; } = history;
    public DuplicatesViewModel Duplicates { get; } = duplicates;
    public ProblemsViewModel Problems { get; } = problems;
    public MergedViewModel Merged { get; } = merged;

    /// <summary>"3 selected" in the status bar; empty when nothing is.</summary>
    [ObservableProperty]
    public partial string SelectionText { get; private set; } = "";

    /// <summary>A screen shown over the dimmed shell (<see cref="FirstRunViewModel"/> or
    /// <see cref="ScanProgressViewModel"/>), or null. The view picks its look through the ViewLocator.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverlay))]
    [NotifyCanExecuteChangedFor(nameof(RescanCommand), nameof(OrganizeCommand))]
    public partial ViewModelBase? Overlay { get; private set; }

    public bool HasOverlay => Overlay is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLibrary))]
    [NotifyCanExecuteChangedFor(nameof(RescanCommand), nameof(OrganizeCommand))]
    public partial LibraryInfo? CurrentLibrary { get; private set; }

    /// <summary>The library's files as last loaded: the Organize wizard works on these.</summary>
    private IReadOnlyList<IndexedFile> _files = [];

    public bool HasLibrary => CurrentLibrary is not null;

    /// <summary>
    /// What the top-bar pill shows. Display only: file operations check the game themselves right before they
    /// start (CLAUDE.md rule 4) instead of trusting this, which can be up to one poll interval old.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameStatusText), nameof(IsGameRunningWarning))]
    public partial GameState GameState { get; private set; } = GameState.Checking;

    public string GameStatusText => GameState switch
    {
        GameState.Running => "Sims 4 is running",
        GameState.NotRunning => "Game not running",
        GameState.Unknown => "Couldn't check for the game",
        _ => "Checking for the game…",
    };

    /// <summary>For the pill's amber style (a class binding needs a plain bool). "Unknown" is never shown as safe.</summary>
    public bool IsGameRunningWarning => GameState is GameState.Running or GameState.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilesText))]
    public partial int FileCount { get; private set; }

    public string FilesText => FileCount == 1 ? "1 file" : $"{FileCount:N0} files";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long TotalSizeBytes { get; private set; }

    public string SizeText => Formatting.FileSize(TotalSizeBytes, CultureInfo.CurrentCulture);

    [ObservableProperty]
    public partial string LastScanText { get; private set; } = "";

    /// <summary>A problem the user should know about (e.g. a failed rescan), shown as a banner. Null when all is well.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>
    /// Called once when the window opens. Never throws: failures end up in <see cref="Problem"/> and the log,
    /// because nothing above this method could show them better.
    /// </summary>
    public async Task StartAsync()
    {
        // The panes talk through the shell: the sidebar picks what the library shows, the library's selection
        // fills the details pane.
        Sidebar.ScopeSelected += (_, scope) => OnScopeSelected(scope);
        Library.SelectionChanged += (_, _) => OnSelectionChanged();
        Library.ActionRequested += (_, request) => RequestFileAction(request);
        Details.ActionRequested += (_, request) => RequestFileAction(request);
        History.ActionRequested += (_, request) => RequestHistoryAction(request);
        Duplicates.TrashRequested += (_, choices) => RequestDuplicateTrash(choices);
        Duplicates.UndoRequested += (_, record) => RequestHistoryAction(new HistoryRequest(HistoryAction.Undo, record));
        SubscribeProblems();
        SubscribeMerging();
        SubscribeLocking();
        SubscribeCategories();

        _gameWatch = WatchGameAsync(_lifetime.Token);
        IsOpening = true;
        try
        {
            await database.InitializeAsync(_lifetime.Token);
            var all = await libraries.ListAsync(_lifetime.Token);

            if (all.FirstOrDefault(l => l.LastScanUtc is not null) is { } scanned)
            {
                await ShowLibraryAsync(scanned);
                return;
            }

            // A library that exists but was never scanned: the first scan was cancelled. Offer the same folder again.
            var unscanned = all.Count > 0 ? all[0].RootPath : null;
            ShowFirstRun(unscanned ?? findDefaultGameFolder()?.Root, notice: null, error: null);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The window closed during start-up.
        }
        catch (Exception e)
        {
            LogStartFailed(logger, e);
            Problem = $"CC Organizer couldn't open its index: {e.Message}";
        }
        finally
        {
            IsOpening = false;
        }
    }

    /// <summary>
    /// Start-up: the saved library is being read. The library area shows "Opening your library…" over it until the
    /// library or the first-run screen replaces it (design/busy-feedback.html, frame 1).
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RescanCommand), nameof(OrganizeCommand))]
    public partial bool IsOpening { get; private set; }

    private void OnScopeSelected(LibraryScope scope)
    {
        Page = scope.Kind switch
        {
            ScopeKind.History => ShellPage.History,
            ScopeKind.Duplicates => ShellPage.Duplicates,
            ScopeKind.Problems => ShellPage.Problems,
            ScopeKind.Merged => ShellPage.Merged,
            _ => ShellPage.Library,
        };
        if (Page == ShellPage.Library)
        {
            Library.ShowScope(scope);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRescan))]
    private async Task RescanAsync()
    {
        if (CurrentLibrary is { } current)
        {
            await ScanAsync(new GamePaths(current.RootPath));
        }
    }

    private bool CanRescan() => CurrentLibrary is not null && Overlay is null && !IsWorking && !IsOpening;

    /// <summary>Opens the Organize wizard over the library: creator review, preview, apply.</summary>
    [RelayCommand(CanExecute = nameof(CanRescan))]
    private async Task OrganizeAsync()
    {
        if (CurrentLibrary is not { } current)
        {
            return;
        }

        var paths = new GamePaths(current.RootPath);
        // From the database, not the shell's copy: organize must plan with every lock that's saved, whatever reload
        // is still under way. The category names too, so the folders match what the Categories screen saved.
        LockSet locks;
        CategoryCatalog categories;
        IReadOnlyDictionary<long, CategoryKey> assignments;
        try
        {
            locks = await lockRepository.GetAsync(current.Id, _lifetime.Token);
            categories = await categoryRepository.GetAsync(current.Id, _lifetime.Token);
            assignments = await categoryRepository.AssignmentsAsync(current.Id, _lifetime.Token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Problem = $"The locked folders or category names couldn't be read, so organize didn't open: {e.Message}";
            LogLockFailed(logger, e);
            return;
        }

        var review = new CreatorReviewViewModel(creators, _files, time, logger, new CategoryLabels(categories));
        var preview = new OrganizePreviewViewModel(paths, current, _files, creators, backups, logger)
        {
            Locks = locks,
            Categories = categories,
            Assignments = assignments,
            RequestLock = async request =>
            {
                await LockAsync(request);
                return await lockRepository.GetAsync(current.Id, _lifetime.Token);
            },
        };
        var apply = new OrganizeApplyViewModel(journal, game, current, paths, backups, time, logger, _lifetime.Token);
        var wizard = new OrganizeWizardViewModel(review, preview, apply) { GameState = GameState };
        preview.EditCategories = catalog => EditCategoriesInWizardAsync(wizard, catalog);
        wizard.Closed += (_, _) => WizardClosing = CloseWizardAsync(wizard);
        Overlay = wizard;

        try
        {
            await review.LoadAsync();
        }
        catch (Exception e)
        {
            Overlay = null;
            Problem = $"The creators couldn't be loaded: {e.Message}";
            LogOrganizeFailed(logger, current.RootPath, e);
        }
    }

    private void ShowFirstRun(string? folder, string? notice, string? error) =>
        Overlay = new FirstRunViewModel(dialogs, ScanAsync)
        {
            FolderPath = folder ?? "",
            Notice = notice,
            Error = error,
        };

    private async Task ScanAsync(GamePaths paths)
    {
        Problem = null;
        using var scan = new ScanProgressViewModel(paths.Root);
        Overlay = scan;

        // Created here, on the UI thread, so its callbacks run on the UI thread too: the scan reports from
        // background threads, and Progress<T> posts each report back through the captured SynchronizationContext.
        var progress = new Progress<ScanProgress>(scan.Report);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(scan.Token, _lifetime.Token);

        try
        {
            var result = await indexer.IndexAsync(paths, options: null, progress, cancel.Token);
            scan.ShowPreparing(); // the dialog stays until the library replaces it
            await ShowLibraryAsync(result.Library);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The app is closing; there's no screen left to update.
        }
        catch (OperationCanceledException) when (scan.Token.IsCancellationRequested)
        {
            LogScanCancelled(logger, paths.Root);
            if (CurrentLibrary is null)
            {
                ShowFirstRun(paths.Root, notice: "The scan was cancelled and nothing was saved. Start it again whenever you're ready.", error: null);
            }
            else
            {
                Overlay = null;
            }
        }
        catch (Exception e)
        {
            LogScanFailed(logger, paths.Root, e);
            if (CurrentLibrary is null)
            {
                ShowFirstRun(paths.Root, notice: null, error: $"The scan failed: {e.Message}");
            }
            else
            {
                Overlay = null;
                Problem = $"The scan failed: {e.Message}";
            }
        }
    }

    /// <summary>For tests: the reload after the Organize wizard closed (it never throws).</summary>
    internal Task WizardClosing { get; private set; } = Task.CompletedTask;

    private async Task CloseWizardAsync(OrganizeWizardViewModel wizard)
    {
        Overlay = null;
        var apply = wizard.Apply;
        if ((!wizard.Review.Changed && !apply.Applied && !wizard.CategoriesChanged) || CurrentLibrary is not { } library)
        {
            return;
        }

        try
        {
            // Detect again with the new rules; after organizing, the files' new paths, the Undo link and,
            // if the batch stopped, the recovery banner.
            await ShowLibraryAsync(library);
            if (apply.IsDone)
            {
                OfferThumbnailCacheClear = await Task.Run(() => OperationPlanner.ClearThumbnailCache(new GamePaths(library.RootPath)) is not null);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Problem = $"The library couldn't be reloaded: {e.Message}";
            LogOrganizeFailed(logger, library.RootPath, e);
        }
    }

    private async Task ShowLibraryAsync(LibraryInfo library)
    {
        var listed = await files.ListAsync(library.Id, _lifetime.Token);
        var identical = await files.GetDuplicatesAsync(library.Id, _lifetime.Token);
        var sameResources = await files.GetSameResourceGroupsAsync(library.Id, _lifetime.Token);
        var duplicates = DuplicateFinder.Build(identical, sameResources);
        var duplicateIds = duplicates.SelectMany(g => g.Files).Select(f => f.Id).ToHashSet();
        var paths = new GamePaths(library.RootPath);
        var merges = await FindMergesAsync(library, listed);
        var mergedFrom = merges.ToDictionary(m => m.File.Id, m => m.Record.Files.Count);

        // Creator detection (with the rules saved in the creator review) and readable names for every file:
        // a few milliseconds per thousand, but off the UI thread.
        var rules = await creators.GetRuleSetAsync(_lifetime.Token);
        var assignmentGeneration = _assignmentGeneration;
        var names = new CategoryLabels(await categoryRepository.GetAsync(library.Id, _lifetime.Token));
        var assignments = await categoryRepository.AssignmentsAsync(library.Id, _lifetime.Token);
        var lockGeneration = _lockGeneration;
        var locks = await lockRepository.GetAsync(library.Id, _lifetime.Token);
        var missingLocked = await MissingLockedFoldersAsync(library, locks);
        var items = await Task.Run(
            () => LibraryItem.BuildAll(listed, paths, duplicateIds, rules, mergedFrom, locks, names, assignments), _lifetime.Token);
        _files = listed;
        var problemsSnapshot = await GatherProblemsAsync(library, listed, items, duplicates);

        // A lock saved while this reload was reading must not be overwritten by the older snapshot read above:
        // read again until no lock changed in between (Library.Load applies them to the items).
        while (lockGeneration != _lockGeneration)
        {
            lockGeneration = _lockGeneration;
            locks = await lockRepository.GetAsync(library.Id, _lifetime.Token);
            missingLocked = await MissingLockedFoldersAsync(library, locks);
        }

        // The same for categories: a "Move to category…" saved meanwhile (or a new category it made) means these items show
        // the old categories. Read them again and rebuild until nothing changed in between.
        while (assignmentGeneration != _assignmentGeneration)
        {
            assignmentGeneration = _assignmentGeneration;
            names = new CategoryLabels(await categoryRepository.GetAsync(library.Id, _lifetime.Token));
            assignments = await categoryRepository.AssignmentsAsync(library.Id, _lifetime.Token);
            var rebuiltNames = names;
            var rebuiltAssignments = assignments;
            items = await Task.Run(
                () => LibraryItem.BuildAll(listed, paths, duplicateIds, rules, mergedFrom, locks, rebuiltNames, rebuiltAssignments), _lifetime.Token);
            problemsSnapshot = await GatherProblemsAsync(library, listed, items, duplicates);
        }

        CurrentLibrary = library;
        _locks = locks;
        _items = items;
        _names = names;
        foreach (var item in items)
        {
            item.ApplyLocks(locks); // before the sidebar counts them
        }

        Sidebar.Load(items, LibraryQuery.RecentSince(items, time.GetUtcNow()), duplicates.Count, CountProblemFiles(problemsSnapshot), merges.Count);
        Library.Load(items, Sidebar.ActiveScope, locks, missingLocked);
        Duplicates.Load(duplicates, items.ToDictionary(i => i.Id));
        Problems.Load(problemsSnapshot);
        Merged.Load(merges, items.ToDictionary(i => i.Id), OriginalCreators(merges, rules));
        FileCount = items.Count;
        TotalSizeBytes = items.Sum(i => i.File.SizeBytes);
        LastScanText = library.LastScanUtc is { } scanned
            ? "Last scan " + Formatting.When(scanned, time.GetUtcNow(), time.LocalTimeZone, CultureInfo.CurrentCulture)
            : "";
        Overlay = null;
        await RefreshJournalAsync(library);
    }

    // The wizard's Apply button waits while the game runs, so it follows the same check as the top-bar pill.
    partial void OnGameStateChanged(GameState value)
    {
        if (Overlay is OrganizeWizardViewModel wizard)
        {
            wizard.GameState = value;
        }
    }

    private void OnSelectionChanged()
    {
        var selected = Library.SelectedItems;
        SelectionText = selected.Count == 0 ? "" : $"{selected.Count:N0} selected";
        Details.Show(selected);
    }

    private async Task WatchGameAsync(CancellationToken ct)
    {
        try
        {
            // No ConfigureAwait in App code: each loop iteration resumes on the UI thread, so setting a bound
            // property here is safe.
            // The watcher yields only changes, and keeps polling after a failed check (null), so this loop
            // runs until the app closes.
            await foreach (var running in game.WatchAsync(GamePollInterval, ct))
            {
                GameState = running switch
                {
                    true => GameState.Running,
                    false => GameState.NotRunning,
                    null => GameState.Unknown,
                };

                if (running is null)
                {
                    LogGameCheckFailed(logger);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // App closing.
        }
    }

    /// <summary>Stops the game check and any running scan. Safe to call more than once.</summary>
    public void Dispose()
    {
        _lifetime.Cancel();
        Details.Dispose();
        Duplicates.Dispose();
    }

    /// <summary>For tests: the game-watch loop, which ends once the ViewModel is disposed.</summary>
    internal Task GameWatch => _gameWatch;

    [LoggerMessage(Level = LogLevel.Error, Message = "Start-up failed")]
    private static partial void LogStartFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Scan of {Root} cancelled by the user")]
    private static partial void LogScanCancelled(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Error, Message = "Scan of {Root} failed")]
    private static partial void LogScanFailed(ILogger logger, string root, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Organizing {Root} failed")]
    private static partial void LogOrganizeFailed(ILogger logger, string root, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't check whether the game is running; will keep trying")]
    private static partial void LogGameCheckFailed(ILogger logger);
}
