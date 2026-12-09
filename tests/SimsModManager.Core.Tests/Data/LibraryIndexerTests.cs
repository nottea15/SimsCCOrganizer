using SimsModManager.Core.Classification;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

/// <summary>Incremental scanning and the library queries, against a real SQLite file in a temp folder.</summary>
public sealed class LibraryIndexerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly Database _db;
    private readonly LibraryRepository _libraries;
    private readonly FileRepository _files;
    private readonly LibraryIndexer _indexer;
    private readonly GamePaths _paths;

    public LibraryIndexerTests()
    {
        _db = new Database(_temp.Combine("index.db"));
        _libraries = new LibraryRepository(_db);
        _files = new FileRepository(_db);
        _indexer = new LibraryIndexer(_libraries, _files);
        _paths = new GamePaths(_temp.Combine("The Sims 4"));
    }

    public void Dispose()
    {
        _db.Dispose(); // release pooled connections first, so the temp folder can be deleted
        _temp.Dispose();
    }

    private string Mods(string relative) => Path.Combine(_paths.Mods, relative);

    private async Task BuildLibraryAsync()
    {
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(Mods(@"CAS\hair.package"));
        await new PackageBuilder().AddCasPart(bodyType: 6).SaveAsync(Mods(@"CAS\top_100%_cotton.package"));
        await new PackageBuilder().AddObject().SaveAsync(Mods(@"BB\sofa.package"));
        File.Copy(Mods(@"CAS\hair.package"), Mods("hair_copy.package"));

        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(shared).SaveAsync(Mods("override_a.package"));
        await new PackageBuilder().AddObject(shared).AddStringTable().SaveAsync(Mods("override_b.package"));

        // Too deep for the default Resource.cfg depth (5): the game never loads it, so it can't conflict.
        await new PackageBuilder().AddObject(shared).AddClip().SaveAsync(Mods(@"a\b\c\d\e\f\deep_override.package"));
        await File.WriteAllTextAsync(Mods("broken.package"), "not a package");
    }

    [Fact]
    public async Task FirstScan_InspectsEverything_SecondScan_SkipsUnchanged()
    {
        await BuildLibraryAsync();

        var first = await _indexer.IndexAsync(_paths);
        Assert.True(first.FullRescan);
        Assert.Equal(8, first.Inspected);
        Assert.Equal(0, first.Unchanged);

        var second = await _indexer.IndexAsync(_paths);
        Assert.False(second.FullRescan);
        Assert.Equal(0, second.Inspected);
        Assert.Equal(8, second.Unchanged);
        Assert.Equal(0, second.Removed);
    }

    [Fact]
    public async Task ChangedFile_IsReinspected_AndItsResourcesReplaced()
    {
        await BuildLibraryAsync();
        await _indexer.IndexAsync(_paths);

        // Same name, new content: the hair becomes a pair of shoes.
        await new PackageBuilder().AddCasPart(bodyType: 8).AddCasPart(bodyType: 8).SaveAsync(Mods(@"CAS\hair.package"));
        var result = await _indexer.IndexAsync(_paths);

        var changed = Assert.Single(result.Scan.Files);
        Assert.Equal(@"CAS\hair.package", changed.RelativePath);
        var stored = Assert.Single(await _files.QueryAsync(result.Library.Id, new FileQuery { Search = "CAS\\hair" }));
        Assert.Equal(CasSubcategory.Shoes, stored.Classification.CasSubcategory);

        // The hair duplicate is gone now that the contents differ.
        Assert.Empty(await _files.GetDuplicatesAsync(result.Library.Id));
    }

    [Fact]
    public async Task DeletedFile_IsSoftRemoved_AndComesBackIfRestored()
    {
        await BuildLibraryAsync();
        await _indexer.IndexAsync(_paths);
        var backup = _temp.Combine("sofa.backup");
        File.Move(Mods(@"BB\sofa.package"), backup); // test-only file shuffling inside the temp folder

        var afterDelete = await _indexer.IndexAsync(_paths);
        Assert.Equal(1, afterDelete.Removed);
        Assert.Empty(await _files.QueryAsync(afterDelete.Library.Id, new FileQuery { Search = "sofa" }));

        File.Move(backup, Mods(@"BB\sofa.package"));
        var afterRestore = await _indexer.IndexAsync(_paths);
        Assert.Equal(0, afterRestore.Inspected); // same size and timestamp: the stored row is simply revived
        Assert.Single(await _files.QueryAsync(afterRestore.Library.Id, new FileQuery { Search = "sofa" }));
    }

    [Theory]
    [InlineData("ВОЛОСЫ", "волосы")] // Cyrillic: SQLite's NOCASE would treat these as different paths
    [InlineData("ÉLAN", "élan")]
    [InlineData("Hair", "HAIR")]
    public async Task CaseOnlyFolderRename_KeepsFiles_AndStoresNewCasing(string before, string after)
    {
        // Regression (review): a case-only rename used to soft-remove every file in the folder, permanently.
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(Mods($@"{before}\bob.package"));
        await _indexer.IndexAsync(_paths);

        // Windows can't rename "A" to "a" directly, hence the detour (test-only, inside the temp folder).
        Directory.Move(Mods(before), Mods("tmp-rename"));
        Directory.Move(Mods("tmp-rename"), Mods(after));
        var result = await _indexer.IndexAsync(_paths);

        Assert.Equal(0, result.Removed);
        Assert.Equal(0, result.Inspected); // same content, size and time: only the stored casing changes
        var stored = Assert.Single(await _files.QueryAsync(result.Library.Id, new FileQuery { Search = before }));
        Assert.Equal($@"{after}\bob.package", stored.RelativePath);

        // A later edit updates the same row instead of creating a second one.
        await new PackageBuilder().AddCasPart(bodyType: 6).SaveAsync(Mods($@"{after}\bob.package"));
        var edited = await _indexer.IndexAsync(_paths);
        Assert.Equal(1, edited.Inspected);
        Assert.Single(await _files.QueryAsync(result.Library.Id, new FileQuery()));
    }

    [Fact]
    public async Task InstanceIdsWithTopBitSet_RoundTrip()
    {
        // Real instance ids are 64-bit hashes; half of them don't fit in a signed long without the unchecked cast.
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        const ulong big = 0xF00D_CAFE_DEAD_BEEF;
        await new PackageBuilder().AddObject(big).SaveAsync(Mods("a.package"));
        await new PackageBuilder().AddObject(big).AddClip().SaveAsync(Mods("b.package"));

        var result = await _indexer.IndexAsync(_paths);

        var conflicts = await _files.GetConflictsAsync(result.Library.Id);
        Assert.Equal(4, conflicts.Count);
        Assert.All(conflicts, c => Assert.Equal(big, c.Key.Instance));
    }

    [Fact]
    public async Task ListLibraries_ScannedFirst_ThenNeverScanned()
    {
        // The app reopens the most recently scanned library; a never-scanned one (first scan cancelled) comes after.
        await BuildLibraryAsync();
        var older = new GamePaths(_temp.Combine("Older"));
        Directory.CreateDirectory(older.Mods);
        await _indexer.IndexAsync(older);
        await _indexer.IndexAsync(_paths);
        var neverScanned = await _libraries.GetOrCreateAsync(_temp.Combine("Cancelled"));

        var list = await _libraries.ListAsync();

        Assert.Equal([_paths.Root, older.Root, neverScanned.RootPath], list.Select(l => l.RootPath));
        Assert.Null(list[2].LastScanUtc);
    }

    [Fact]
    public async Task ListLibraries_EmptyDatabase_IsEmpty()
    {
        await _db.InitializeAsync();
        Assert.Empty(await _libraries.ListAsync());
    }

    [Fact]
    public async Task ToolOnlyResources_AreNotConflicts_InTheIndex()
    {
        // Same regression as the in-memory scan: a shared Sims 4 Studio merge manifest is not a conflict.
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        await new PackageBuilder().AddCasPart(8).Add(ResourceTypes.S4sMergedPackageManifest, 0, 0, [1, 2, 3]).SaveAsync(Mods("slippers.package"));
        await new PackageBuilder().AddCasPart(6).Add(ResourceTypes.S4sMergedPackageManifest, 0, 0, [4, 5, 6, 7]).SaveAsync(Mods("lingerie.package"));

        var result = await _indexer.IndexAsync(_paths);

        Assert.Empty(await _files.GetConflictsAsync(result.Library.Id));
    }

    [Fact]
    public async Task CancelledIndex_WritesNothing()
    {
        await BuildLibraryAsync();
        using var cts = new CancellationTokenSource();
        var options = new ScanOptions { ProgressInterval = 1, MaxDegreeOfParallelism = 1 };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _indexer.IndexAsync(_paths, options, new CancelOnFirstReport(cts), cts.Token));

        var library = await _libraries.GetOrCreateAsync(_paths.Root);
        Assert.Empty(await _files.QueryAsync(library.Id, new FileQuery()));
        Assert.Null(library.LastScanUtc);
        Assert.True((await _indexer.IndexAsync(_paths)).FullRescan); // the next scan starts from scratch
    }

    private sealed class CancelOnFirstReport(CancellationTokenSource cts) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => cts.Cancel();
    }

    [Fact]
    public async Task ResourceCfgChange_ForcesFullRescan()
    {
        await BuildLibraryAsync();
        await _indexer.IndexAsync(_paths);

        // Depth 0: only packages directly in Mods load, so every package in a subfolder is now too deep.
        // Their files didn't change, so only a full rescan can get this right.
        await File.WriteAllTextAsync(_paths.ResourceCfg, "PackedFile *.package");
        var result = await _indexer.IndexAsync(_paths);

        Assert.True(result.FullRescan);
        Assert.Equal(9, result.Inspected); // 8 files + the new Resource.cfg itself
        var tooDeep = await _files.QueryAsync(result.Library.Id, new FileQuery { AnyProblem = FileProblems.PackageTooDeep });
        Assert.Equal(
            [@"a\b\c\d\e\f\deep_override.package", @"BB\sofa.package", @"CAS\hair.package", @"CAS\top_100%_cotton.package"],
            tooDeep.Select(f => f.RelativePath));
    }

    [Fact]
    public async Task UnreadableFile_IsRetriedOnNextScan()
    {
        await BuildLibraryAsync();
        LibraryInfo library;
        using (new FileStream(Mods(@"BB\sofa.package"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            library = (await _indexer.IndexAsync(_paths)).Library;
        }

        var locked = Assert.Single(await _files.QueryAsync(library.Id, new FileQuery { AnyProblem = FileProblems.Unreadable }));
        Assert.Equal(@"BB\sofa.package", locked.RelativePath);

        var retry = await _indexer.IndexAsync(_paths);
        Assert.Equal(@"BB\sofa.package", Assert.Single(retry.Scan.Files).RelativePath);
        Assert.Empty(await _files.QueryAsync(library.Id, new FileQuery { AnyProblem = FileProblems.Unreadable }));
    }

    [Fact]
    public async Task Queries_ByCategory_Search_Duplicates_Conflicts()
    {
        await BuildLibraryAsync();
        var library = (await _indexer.IndexAsync(_paths)).Library;

        var counts = await _files.GetCategoryCountsAsync(library.Id);
        Assert.Equal(2, counts.Single(c => c.Category == Category.CreateASim && c.CasSubcategory == CasSubcategory.Hair).Files);
        Assert.Equal(1, counts.Single(c => c.Category == Category.Corrupt).Files);

        var buildBuy = await _files.QueryAsync(library.Id, new FileQuery { Category = Category.BuildBuy });
        Assert.Equal(4, buildBuy.Count);

        // '%' and '_' in the search text are literal characters, not LIKE wildcards.
        Assert.Equal(@"CAS\top_100%_cotton.package", Assert.Single(await _files.QueryAsync(library.Id, new FileQuery { Search = "100%_" })).RelativePath);
        Assert.Empty(await _files.QueryAsync(library.Id, new FileQuery { Search = "1_0" }));

        var paged = await _files.QueryAsync(library.Id, new FileQuery { Limit = 3, Offset = 3 });
        Assert.Equal(3, paged.Count);

        var duplicate = Assert.Single(await _files.GetDuplicatesAsync(library.Id));
        Assert.Equal([@"CAS\hair.package", "hair_copy.package"], duplicate.Files.Select(f => f.RelativePath));

        // override_a ↔ override_b share 4 object resources. The string table is ignored, the deep package
        // isn't loaded by the game, and the identical hair copies are duplicates, not conflicts.
        var conflicts = await _files.GetConflictsAsync(library.Id);
        Assert.Equal(4, conflicts.Count);
        Assert.All(conflicts, c => Assert.Equal(["override_a.package", "override_b.package"], c.Files.Select(f => f.RelativePath)));
    }

    [Fact]
    public async Task List_ReturnsEveryLiveFile_ByPath_WithFirstSeen()
    {
        await BuildLibraryAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);
        var library = (await _indexer.IndexAsync(_paths)).Library;
        File.Copy(Mods("hair_copy.package"), Mods("zz_new.package"));
        await _indexer.IndexAsync(_paths);

        var all = await _files.ListAsync(library.Id);

        Assert.Equal(9, all.Count);
        Assert.Equal(all.Select(f => f.RelativePath).Order(StringComparer.OrdinalIgnoreCase), all.Select(f => f.RelativePath));
        Assert.All(all, f => Assert.True(f.FirstSeenUtc >= before));

        // First seen is set once: the rescan didn't move the old files' date, only the new file has a later one.
        var hair = all.Single(f => f.RelativePath == "hair_copy.package");
        Assert.True(all.Single(f => f.RelativePath == "zz_new.package").FirstSeenUtc > hair.FirstSeenUtc);
        Assert.Equal(DateTimeKind.Utc, hair.FirstSeenUtc.Kind);
    }

    [Fact]
    public async Task List_SkipsRemovedFiles_AndOtherLibraries()
    {
        await BuildLibraryAsync();
        var library = (await _indexer.IndexAsync(_paths)).Library;
        var other = new GamePaths(_temp.Combine("Other"));
        await new PackageBuilder().AddTuning().SaveAsync(Path.Combine(other.Mods, "tuning.package"));
        await _indexer.IndexAsync(other);

        File.Move(Mods(@"BB\sofa.package"), _temp.Combine("sofa.backup")); // test-only file shuffling inside the temp folder
        await _indexer.IndexAsync(_paths);

        var all = await _files.ListAsync(library.Id);
        Assert.DoesNotContain(all, f => f.RelativePath.Contains("sofa", StringComparison.Ordinal));
        Assert.DoesNotContain(all, f => f.RelativePath == "tuning.package");
    }

    [Fact]
    public async Task EmptyModsFolder_QueriesReturnEmpty()
    {
        // Regression: with no rows, SQLite can't tell an aggregate column's type, and Dapper refused to map COUNT(*).
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        var library = (await _indexer.IndexAsync(_paths)).Library;

        Assert.Empty(await _files.GetCategoryCountsAsync(library.Id));
        Assert.Empty(await _files.ListAsync(library.Id));
        Assert.Empty(await _files.GetResourceTypeCountsAsync(fileId: 1));
        Assert.Empty(await _files.GetDuplicatesAsync(library.Id));
        Assert.Empty(await _files.GetConflictsAsync(library.Id));
    }

    [Fact]
    public async Task ResourceTypeCounts_PerFile_MostCommonFirst()
    {
        await _db.InitializeAsync();
        Directory.CreateDirectory(_paths.Mods);
        await new PackageBuilder().AddCasPart(bodyType: 2).AddCasPart(bodyType: 2).AddStringTable().SaveAsync(Mods("hair.package"));
        await File.WriteAllTextAsync(Mods("notes.txt"), "hi");
        var library = (await _indexer.IndexAsync(_paths)).Library;
        var files = await _files.ListAsync(library.Id);

        var hair = await _files.GetResourceTypeCountsAsync(files.Single(f => f.RelativePath == "hair.package").Id);
        Assert.Equal(
            [new(ResourceTypes.CasPart, 2), new(ResourceTypes.CasPartThumbnail, 2), new(ResourceTypes.StringTable, 1)],
            hair.ToArray<ResourceTypeCount>());

        Assert.Empty(await _files.GetResourceTypeCountsAsync(files.Single(f => f.RelativePath == "notes.txt").Id));
    }

    [Fact]
    public async Task Database_MatchesInMemoryScan()
    {
        // The SQL duplicate/conflict rules must agree with ModScanner's in-memory ones on a full scan.
        await BuildLibraryAsync();
        var result = await _indexer.IndexAsync(_paths);

        static List<Tgi> Sorted(IEnumerable<Tgi> keys) => [.. keys.OrderBy(k => k.Type).ThenBy(k => k.Group).ThenBy(k => k.Instance)];
        var memoryConflicts = Sorted(result.Scan.Conflicts.Select(c => c.Key));
        var dbConflicts = Sorted((await _files.GetConflictsAsync(result.Library.Id)).Select(c => c.Key));
        Assert.Equal(memoryConflicts, dbConflicts);
        Assert.Equal(result.Scan.Duplicates.Count, (await _files.GetDuplicatesAsync(result.Library.Id)).Count);
    }

    [Fact]
    public void HasChanged_Rules()
    {
        var path = _temp.Combine("x.package");
        File.WriteAllBytes(path, [1, 2, 3]);
        var info = new FileInfo(path);
        var same = new KnownFile(3, info.LastWriteTimeUtc, "hash", FileProblems.None);

        Assert.False(LibraryIndexer.HasChanged(same, info, computeHashes: true));
        Assert.True(LibraryIndexer.HasChanged(same with { SizeBytes = 4 }, info, true));
        Assert.True(LibraryIndexer.HasChanged(same with { LastWriteUtc = info.LastWriteTimeUtc.AddSeconds(-1) }, info, true));
        Assert.True(LibraryIndexer.HasChanged(same with { Problems = FileProblems.Unreadable }, info, true));
        Assert.True(LibraryIndexer.HasChanged(same with { ContentHash = null }, info, computeHashes: true));
        Assert.False(LibraryIndexer.HasChanged(same with { ContentHash = null }, info, computeHashes: false));
    }
}
