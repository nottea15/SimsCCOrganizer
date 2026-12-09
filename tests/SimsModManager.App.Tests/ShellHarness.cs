using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>
/// Real Core services on a temp database plus a sandbox "The Sims 4" folder with three packages, so shell tests
/// exercise the actual first-run → scan → library flow. Only the dialogs and the game check are faked.
/// </summary>
internal sealed class ShellHarness : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly List<MainWindowViewModel> _created = [];

    public ShellHarness(string? databasePath = null)
    {
        Database = new Database(databasePath ?? _temp.Combine("index.db"));
        Libraries = new LibraryRepository(Database);
        Files = new FileRepository(Database);
        Game = new GamePaths(_temp.Combine("The Sims 4"));
    }

    public Database Database { get; }
    public LibraryRepository Libraries { get; }
    public FileRepository Files { get; }
    public GamePaths Game { get; }
    public IDialogService Dialogs { get; } = Substitute.For<IDialogService>();
    public GamePaths? DefaultGameFolder { get; set; }

    /// <summary>What the fake process check returns (it may also throw). Called on the thread pool.</summary>
    public Func<bool> GameCheck { get; set; } = () => false;

    public string Combine(params string[] parts) => _temp.Combine(parts);

    /// <summary>Mods with a hair, a top and a sofa.</summary>
    public async Task CreateSandboxAsync()
    {
        Directory.CreateDirectory(Game.Mods);
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(Path.Combine(Game.Mods, @"CAS\hair.package"));
        await new PackageBuilder().AddCasPart(bodyType: 6).SaveAsync(Path.Combine(Game.Mods, @"CAS\top.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(Game.Mods, @"BB\sofa.package"));
    }

    public MainWindowViewModel CreateShell()
    {
        var shell = new MainWindowViewModel(
            Database,
            Libraries,
            Files,
            new LibraryIndexer(Libraries, Files),
            new GameProcessWatcher(() => GameCheck()),
            Dialogs,
            () => DefaultGameFolder,
            TimeProvider.System,
            NullLogger<MainWindowViewModel>.Instance)
        {
            GamePollInterval = TimeSpan.FromMilliseconds(10),
        };
        _created.Add(shell);
        return shell;
    }

    public void Dispose()
    {
        foreach (var shell in _created)
        {
            shell.Dispose();
        }

        Database.Dispose();
        _temp.Dispose();
    }
}
