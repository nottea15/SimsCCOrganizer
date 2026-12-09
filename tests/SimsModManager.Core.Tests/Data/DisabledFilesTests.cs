using Dapper;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

/// <summary>Mods_Disabled in the scanner and the index, and the 0002 migration that made room for it.</summary>
public sealed class DisabledFilesTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly Database _db;
    private readonly FileRepository _files;
    private readonly LibraryIndexer _indexer;
    private readonly GamePaths _paths;

    public DisabledFilesTests()
    {
        _db = new Database(_temp.Combine("index.db"));
        _files = new FileRepository(_db);
        _indexer = new LibraryIndexer(new LibraryRepository(_db), _files);
        _paths = new GamePaths(_temp.Combine("The Sims 4"));
    }

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Scan_IndexesModsDisabled_SeparatelyFromMods()
    {
        await _db.InitializeAsync();
        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(shared).SaveAsync(Path.Combine(_paths.Mods, "lamp.package"));
        // Same name in both folders (a newer version downloaded after disabling the old one), and the same TGI.
        await new PackageBuilder().AddObject(shared).AddClip().SaveAsync(Path.Combine(_paths.ModsDisabled, "lamp.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(_paths.ModsDisabled, @"a\b\c\d\e\f\deep.package"));

        var result = await _indexer.IndexAsync(_paths);
        var all = await _files.ListAsync(result.Library.Id);

        Assert.Equal(3, all.Count);
        Assert.Equal(2, all.Count(f => f.RelativePath == "lamp.package"));
        Assert.Equal(FileProblems.None, all.Single(f => f.RelativePath.EndsWith("deep.package", StringComparison.Ordinal)).Problems);
        Assert.Empty(await _files.GetConflictsAsync(result.Library.Id)); // the game doesn't load disabled files

        var second = await _indexer.IndexAsync(_paths);
        Assert.Equal(3, second.Unchanged);
        Assert.Equal(0, second.Removed);
    }

    [Fact]
    public async Task Migration0002_KeepsExistingRows_AndTheirChildren()
    {
        // A database as Phase 5 left it: only 0001 applied, with a file, a resource and a tag.
        await _db.RunAsync(async connection =>
        {
            await Migrations.ApplyAsync(connection, [.. Migrations.LoadEmbedded().Where(m => m.Version == 1)], CancellationToken.None);
            await connection.ExecuteAsync("""
                INSERT INTO libraries (id, root_path, root_key, max_package_depth, index_version) VALUES (1, 'R', 'R', 5, 1);
                INSERT INTO files (id, library_id, relative_path, path_key, size_bytes, last_write_utc, kind, depth, category,
                                   first_seen_utc, last_seen_utc)
                VALUES (7, 1, 'a.package', 'A.PACKAGE', 10, 0, 'Package', 0, 'Unknown', 123, 123);
                INSERT INTO resources (file_id, type, grp, instance) VALUES (7, 1, 2, 3);
                INSERT INTO tags (file_id, tag, tag_key) VALUES (7, 'fav', 'FAV');
                """);
            return 0;
        }, CancellationToken.None);

        await _db.InitializeAsync();

        var file = Assert.Single(await _files.ListAsync(1));
        Assert.Equal(7, file.Id);
        Assert.False(file.Disabled);
        Assert.Equal(new DateTime(123, DateTimeKind.Utc), file.FirstSeenUtc);
        var children = await _db.RunAsync(c => c.QuerySingleAsync<long>("SELECT (SELECT COUNT(*) FROM resources) + (SELECT COUNT(*) FROM tags)"), CancellationToken.None);
        Assert.Equal(2, children);
    }
}
