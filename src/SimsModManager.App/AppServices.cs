using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;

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
    public static IServiceCollection AddCcOrganizer(this IServiceCollection services, string databasePath, Func<TopLevel?> mainWindow)
    {
        // Logging providers (the Serilog file) are added by the caller; tests run without any.
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);

        // Core
        services.AddSingleton(_ => new Database(databasePath));
        services.AddSingleton<LibraryRepository>();
        services.AddSingleton<FileRepository>();
        services.AddSingleton<LibraryIndexer>();
        services.AddSingleton(_ => new GameProcessWatcher());

        // Where a first-time user's game folder probably is. A delegate so tests never look at the real Documents folder.
        services.AddSingleton<Func<GamePaths?>>(GamePaths.TryGetDefault);

        // App services
        services.AddSingleton<IDialogService>(_ => new DialogService(mainWindow));

        // ViewModels. The shell is a singleton: there's one window, and the container disposes it on exit.
        // Screen ViewModels that are IDisposable must not be resolved as transients from the root container
        // (it would keep every instance alive until exit); their owner creates and disposes them, as the shell
        // does with FirstRunViewModel and ScanProgressViewModel.
        services.AddSingleton<MainWindowViewModel>();
        return services;
    }
}
