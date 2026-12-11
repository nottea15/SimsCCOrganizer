using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Merging;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;
using SimsModManager.Core.Thumbnails;

namespace SimsModManager.App;

/// <summary>
/// The DI registrations, kept out of <see cref="App"/> so a test can build the same container and check that
/// every ViewModel can be created.
/// </summary>
/// <remarks>
/// Lifetimes: Singleton = one instance for the whole app (stateless services, the DB, the shell). Transient =
/// a new instance every time it's requested (for future per-screen ViewModels). The app has no "scope" (that's
/// a per-web-request concept), so Scoped isn't used.
/// </remarks>
public static class AppServices
{
    public static IServiceCollection AddCcOrganizer(
        this IServiceCollection services, string databasePath, Func<TopLevel?> mainWindow, string? thumbnailFolder = null, string? trashFolder = null, string? backupFolder = null)
    {
        // Logging providers (the Serilog file) are added by the caller; tests run without any.
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);

        // Core
        services.AddSingleton(_ => new Database(databasePath));
        services.AddSingleton<LibraryRepository>();
        services.AddSingleton<FileRepository>();
        services.AddSingleton<ProblemRepository>();
        services.AddSingleton<MergeRepository>();
        services.AddSingleton<LockRepository>();
        services.AddSingleton<CategoryRepository>();
        services.AddSingleton<Merger>();
        services.AddSingleton<Unmerger>();
        services.AddSingleton<LibraryIndexer>();
        services.AddSingleton(_ => new GameProcessWatcher());
        services.AddSingleton<OperationRepository>();
        services.AddSingleton<CreatorRepository>();
        services.AddSingleton(trashFolder is null ? JournalOptions.Default() : new JournalOptions(trashFolder));
        services.AddSingleton(backupFolder is null ? BackupOptions.Default() : new BackupOptions(backupFolder));
        services.AddSingleton<OperationJournal>(); // one journal, so its one-batch-at-a-time gate covers the whole app
        services.AddSingleton(sp => new ThumbnailStore(thumbnailFolder ?? ThumbnailStore.DefaultFolder(), sp.GetRequiredService<ILogger<ThumbnailStore>>()));

        // Where a first-time user's game folder probably is. A delegate so tests never look at the real Documents folder.
        services.AddSingleton<Func<GamePaths?>>(GamePaths.TryGetDefault);

        // App services
        services.AddSingleton<IDialogService>(_ => new DialogService(mainWindow));
        services.AddSingleton<ISystemShell>(sp => new SystemShell(mainWindow, sp.GetRequiredService<ILogger<SystemShell>>()));
        services.AddSingleton<IThumbnailCache, ThumbnailCache>(); // disposed by the container on exit, with its bitmaps

        // ViewModels. The shell is a singleton: there's one window, and the container disposes it on exit.
        // Screen ViewModels that are IDisposable must not be resolved as transients from the root container
        // (it would keep every instance alive until exit); their owner creates and disposes them, as the shell
        // does with FirstRunViewModel and ScanProgressViewModel.
        services.AddSingleton<SidebarViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<DetailsViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<DuplicatesViewModel>();
        services.AddSingleton<ProblemsViewModel>();
        services.AddSingleton<MergedViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        return services;
    }
}
