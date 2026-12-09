using System.Globalization;
using Serilog;
using SimsModManager.Core;

namespace SimsModManager.App.Services;

/// <summary>Where the app writes its log: %LocalAppData%\SimsModManager\logs\app-YYYYMMDD.log, one file per day.</summary>
public static class AppLogging
{
    public static string LogFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.AppDataFolderName, "logs");

    /// <summary>A Serilog logger for the file. The app's code logs through <c>ILogger&lt;T&gt;</c> and never sees Serilog.</summary>
    public static Serilog.ILogger CreateFileLogger() =>
        new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(LogFolder(), "app-.log"),
                rollingInterval: RollingInterval.Day,
                formatProvider: CultureInfo.InvariantCulture, // the same number/date format on every PC, so logs read alike
                retainedFileCountLimit: 14, // two weeks is enough to diagnose "it broke last week"
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
}
