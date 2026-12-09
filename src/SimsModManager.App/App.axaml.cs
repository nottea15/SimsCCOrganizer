using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog; // only for the AddSerilog extension; the app itself logs through Microsoft's ILogger
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.App.Views;
using SimsModManager.Core.Data;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace SimsModManager.App;

public sealed partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Only the real desktop app builds services. Headless view tests use this App for its styles and
        // create their own ViewModels.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            _services = new ServiceCollection()
                .AddCcOrganizer(Database.DefaultPath(), () => window)
                .AddLogging(logging => logging.AddSerilog(AppLogging.CreateFileLogger(), dispose: true))
                .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

            LogUnhandledExceptions(_services.GetRequiredService<ILogger<App>>());

            var shell = _services.GetRequiredService<MainWindowViewModel>();
            window.DataContext = shell;
            window.Opened += async (_, _) => await shell.StartAsync(); // async void is fine for an event handler; StartAsync never throws
            desktop.MainWindow = window;

            // Disposing the container disposes every service it created: the ViewModel stops its game check,
            // the database releases its file, and Serilog flushes the log.
            desktop.Exit += (_, _) => _services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void LogUnhandledExceptions(ILogger<App> logger)
    {
        // Crashes would otherwise vanish without a trace on the user's PC.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash(logger, e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            LogUnobservedTask(logger, e.Exception);
        Dispatcher.UIThread.UnhandledException += (_, e) =>
            LogCrash(logger, e.Exception);
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled exception")]
    private static partial void LogCrash(ILogger logger, Exception? exception);

    // A failed task nobody awaited: a bug worth fixing, but it doesn't crash the app.
    [LoggerMessage(Level = LogLevel.Error, Message = "Unobserved task exception")]
    private static partial void LogUnobservedTask(ILogger logger, Exception exception);
}
