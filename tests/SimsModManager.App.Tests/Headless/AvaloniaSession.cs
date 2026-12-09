using Avalonia;
using Avalonia.Headless;

namespace SimsModManager.App.Tests.Headless;

/// <summary>
/// One headless Avalonia app for all view tests: the real <see cref="App"/> (so its styles and resources
/// load) on a platform without windows or a screen. Avalonia allows a single UI thread per process, so every
/// view test runs through <see cref="RunAsync"/> on that thread, in the "Avalonia" xUnit collection.
/// </summary>
public sealed class AvaloniaSession : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(AvaloniaSession));

    /// <summary>Called by the session through reflection (same contract as Program.BuildAvaloniaApp).</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia() // real rendering, so tests can capture frames
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Runs <paramref name="test"/> on the Avalonia UI thread and waits for it.</summary>
    public Task RunAsync(Func<Task> test) =>
        _session.Dispatch(async () =>
        {
            await test();
            return true;
        }, CancellationToken.None);

    public void Dispose() => _session.Dispose();
}

[CollectionDefinition("Avalonia")]
public sealed class AvaloniaTestGroup : ICollectionFixture<AvaloniaSession>;
