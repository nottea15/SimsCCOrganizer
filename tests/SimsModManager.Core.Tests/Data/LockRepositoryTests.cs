using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

public sealed class LockRepositoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private readonly TempDirectory _temp = new();
    private readonly Database _db;
    private readonly FileRepository _files;
    private readonly LockRepository _locks;
    private readonly GamePaths _paths;

    public LockRepositoryTests()
    {
        _db = new Database(_temp.Combine("index.db"));
        _files = new FileRepository(_db);
        _locks = new LockRepository(_db);
        _paths = new GamePaths(_temp.Combine("The Sims 4"));
    }

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Folders_LockOnce_AndUnlock_ReportingWhatChanged()
    {
        var library = await IndexAsync();

        Assert.True(await _locks.LockFolderAsync(library, @"My Hair Collection\", Now));
        Assert.False(await _locks.LockFolderAsync(library, "my hair collection", Now)); // same folder
        Assert.Equal(["My Hair Collection"], (await _locks.GetAsync(library)).Folders);

        Assert.True(await _locks.UnlockFolderAsync(library, "MY HAIR COLLECTION"));
        Assert.False(await _locks.UnlockFolderAsync(library, "My Hair Collection"));
        Assert.True((await _locks.GetAsync(library)).IsEmpty);
    }

    [Fact]
    public async Task ModsItself_CantBeLocked()
    {
        var library = await IndexAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => _locks.LockFolderAsync(library, @"\", Now));
    }

    [Fact]
    public async Task Files_LockAndUnlock_ByTheirRow_ReturningOnlyTheOnesThatChanged()
    {
        var library = await IndexAsync("a.package", "b.package");
        var ids = (await _files.ListAsync(library)).Select(f => f.Id).Order().ToList();

        Assert.Equal([ids[0]], await _locks.LockFilesAsync([ids[0]], Now));
        Assert.Equal([ids[1]], await _locks.LockFilesAsync(ids, Now)); // the first was locked already
        Assert.Empty(await _locks.LockFilesAsync([999_999], Now)); // no such file
        Assert.Equal(ids, (await _locks.GetAsync(library)).FileIds.Order());

        Assert.Equal([ids[1]], await _locks.UnlockFilesAsync([ids[1], 999_999]));
        Assert.Equal([ids[0]], (await _locks.GetAsync(library)).FileIds);
    }

    [Fact]
    public async Task Locks_BelongToTheirLibrary()
    {
        var first = await IndexAsync("a.package");
        var other = (await new LibraryRepository(_db).GetOrCreateAsync(_temp.Combine("Other Sims 4"))).Id;
        await _locks.LockFolderAsync(first, "CC", Now);
        await _locks.LockFilesAsync([.. (await _files.ListAsync(first)).Select(f => f.Id)], Now);

        Assert.True((await _locks.GetAsync(other)).IsEmpty);
    }

    private async Task<long> IndexAsync(params string[] packages)
    {
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        foreach (var name in packages)
        {
            await new PackageBuilder().AddObject().SaveAsync(Path.Combine(_paths.Mods, name));
        }

        return (await new LibraryIndexer(new LibraryRepository(_db), _files).IndexAsync(_paths)).Library.Id;
    }
}
