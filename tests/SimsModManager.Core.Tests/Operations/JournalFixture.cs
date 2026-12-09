using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Operations;

/// <summary>
/// A scanned sandbox Sims 4 folder, an index and a journal whose trash is in the same temp folder. Never touches a
/// real game folder (CLAUDE.md rule 1).
/// </summary>
public sealed class JournalFixture : IDisposable
{
    private readonly TempDirectory _temp = new();

    public JournalFixture()
    {
        Database = new Database(_temp.Combine("index.db"));
        Files = new FileRepository(Database);
        Operations = new OperationRepository(Database);
        Libraries = new LibraryRepository(Database);
        Paths = new GamePaths(_temp.Combine("The Sims 4"));
        TrashRoot = _temp.Combine("trash");
        Journal = NewJournal();
    }

    public Database Database { get; }
    public FileRepository Files { get; }
    public OperationRepository Operations { get; }
    public LibraryRepository Libraries { get; }
    public GamePaths Paths { get; }
    public string TrashRoot { get; }
    public OperationJournal Journal { get; }
    public LibraryInfo Library { get; private set; } = new(0, "", 5, 0, null);

    /// <summary>What the game check answers.</summary>
    public bool GameRunning { get; set; }

    /// <summary>A second journal over the same DB, as after an app restart. Options configure its test seams.</summary>
    public OperationJournal NewJournal(Action<JournalStep>? afterStep = null, bool sameVolume = true) =>
        new(Operations, new GameProcessWatcher(() => GameRunning), new JournalOptions(TrashRoot), TimeProvider.System)
        {
            AfterStepExecuted = afterStep,
            SameVolume = sameVolume ? StepExecutor.IsSameVolume : (_, _) => false,
        };

    public string Mods(string relative) => Path.Combine(Paths.Mods, relative);

    public string Disabled(string relative) => Path.Combine(Paths.ModsDisabled, relative);

    /// <summary>Three packages under Mods\CC (two in Hair) and one at the top, scanned into the index.</summary>
    public async Task BuildAsync()
    {
        await Database.InitializeAsync();
        Directory.CreateDirectory(Paths.Mods);
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(Mods(@"CC\Hair\bob.package"));
        await new PackageBuilder().AddCasPart(bodyType: 2).AddCasPart(bodyType: 2).SaveAsync(Mods(@"CC\Hair\braids.package"));
        await new PackageBuilder().AddObject().SaveAsync(Mods(@"CC\sofa.package"));
        await new PackageBuilder().AddObject().SaveAsync(Mods("lamp.package"));
        await RescanAsync();
    }

    public async Task RescanAsync() => Library = (await new LibraryIndexer(Libraries, Files).IndexAsync(Paths)).Library;

    public async Task<IndexedFile> FileAsync(string relativePath, bool disabled = false) =>
        (await Files.ListAsync(Library.Id)).Single(f => f.RelativePath == relativePath && f.Disabled == disabled);

    public async Task<IReadOnlyList<IndexedFile>> FilesAsync(params string[] relativePaths) =>
        [.. (await Files.ListAsync(Library.Id)).Where(f => relativePaths.Contains(f.RelativePath))];

    public void Dispose()
    {
        Journal.Dispose();
        Database.Dispose();
        _temp.Dispose();
    }
}
