using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Merging;
using SimsModManager.Core.Operations;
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
    private readonly List<OperationJournal> _journals = [];

    public ShellHarness(string? databasePath = null)
    {
        Database = new Database(databasePath ?? _temp.Combine("index.db"));
        Libraries = new LibraryRepository(Database);
        Files = new FileRepository(Database);
        Operations = new OperationRepository(Database);
        Game = new GamePaths(_temp.Combine("The Sims 4"));
    }

    public OperationRepository Operations { get; }

    /// <summary>The app's trash, inside the temp folder.</summary>
    public string TrashRoot => _temp.Combine("trash");

    /// <summary>Where Organize puts its backup zips, inside the temp folder.</summary>
    public string BackupRoot => _temp.Combine("backups");

    public Database Database { get; }
    public LibraryRepository Libraries { get; }
    public FileRepository Files { get; }
    public GamePaths Game { get; }
    public IDialogService Dialogs { get; } = Substitute.For<IDialogService>();
    public GamePaths? DefaultGameFolder { get; set; }

    /// <summary>What the fake process check returns (it may also throw). Called on the thread pool.</summary>
    public Func<bool> GameCheck { get; set; } = () => false;

    public string Combine(params string[] parts) => _temp.Combine(parts);

    /// <summary>
    /// Mods with a hair and a top by simsTrouble (the top twice: a duplicate), and a named sofa by an unknown creator.
    /// Thumbnails are real images, so view tests can show them.
    /// </summary>
    public async Task CreateSandboxAsync()
    {
        Directory.CreateDirectory(Game.Mods);
        await new PackageBuilder().AddCasPart(bodyType: 2, thumbnail: TestImages.TranslucentJpeg(64, 64, 240, 107, 168))
            .SaveAsync(Path.Combine(Game.Mods, @"CAS\simsTrouble_WavyBob_Hair.package"));
        await new PackageBuilder().AddCasPart(bodyType: 6, thumbnail: TestImages.Png(64, 64, 76, 141, 246))
            .SaveAsync(Path.Combine(Game.Mods, @"CAS\simsTrouble_Top.package"));
        File.Copy(Path.Combine(Game.Mods, @"CAS\simsTrouble_Top.package"), Path.Combine(Game.Mods, "top copy.package"));
        await new PackageBuilder().AddObject(nameKey: 0x50FA, thumbnail: TestImages.Png(64, 64, 22, 180, 126))
            .AddStringTable(new Dictionary<uint, string> { [0x50FA] = "Velvet Sofa" })
            .SaveAsync(Path.Combine(Game.Mods, @"BB\sofa.package"));
    }

    /// <summary>No thumbnails unless a test sets one up (real decoding needs the Avalonia platform).</summary>
    public IThumbnailCache Thumbnails { get; set; } = Substitute.For<IThumbnailCache>();

    public ISystemShell SystemShell { get; } = Substitute.For<ISystemShell>();

    public CreatorRepository Creators => new(Database);

    public LockRepository Locks => new(Database);
    public CategoryRepository Categories => new(Database);

    public MainWindowViewModel CreateShell()
    {
        var library = new LibraryViewModel(Thumbnails, SystemShell, TimeProvider.System) { SearchDelay = TimeSpan.FromMilliseconds(1) };
        var details = new DetailsViewModel(Files, Thumbnails, SystemShell, TimeProvider.System, NullLogger<DetailsViewModel>.Instance);
        var watcher = new GameProcessWatcher(() => GameCheck());
        var journal = new OperationJournal(Operations, watcher, new JournalOptions(TrashRoot), TimeProvider.System);
        _journals.Add(journal);
        var shell = new MainWindowViewModel(
            Database,
            Libraries,
            Files,
            new LibraryIndexer(Libraries, Files),
            journal,
            Operations,
            Creators,
            new BackupOptions(BackupRoot),
            watcher,
            Dialogs,
            () => DefaultGameFolder,
            new SidebarViewModel(),
            library,
            details,
            new HistoryViewModel(TimeProvider.System),
            new DuplicatesViewModel(Thumbnails, TimeProvider.System),
            new ProblemsViewModel(SystemShell, TimeProvider.System),
            new ProblemRepository(Database),
            new MergedViewModel(TimeProvider.System),
            new MergeRepository(Database),
            new LockRepository(Database),
            new CategoryRepository(Database),
            new Merger(journal, new MergeRepository(Database), new LibraryIndexer(Libraries, Files), TimeProvider.System),
            new Unmerger(journal, new LibraryIndexer(Libraries, Files)),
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

        foreach (var journal in _journals)
        {
            journal.Dispose();
        }

        Database.Dispose();
        _temp.Dispose();
    }
}
