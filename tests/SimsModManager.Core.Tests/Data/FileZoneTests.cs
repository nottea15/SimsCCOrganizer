using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

/// <summary>Zone.Identifier streams travel from the scan into the index (migration 0003), for creator detection.</summary>
public sealed class FileZoneTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly Database _db;
    private readonly FileRepository _files;
    private readonly LibraryIndexer _indexer;
    private readonly GamePaths _paths;

    public FileZoneTests()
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
    public async Task TheScan_StoresWhereAFileCameFrom()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // streams are an NTFS feature
        }

        await _db.InitializeAsync();
        var hair = Path.Combine(_paths.Mods, "ribbon ponytail.package");
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(hair);
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(_paths.Mods, "sofa.package"));
        await File.WriteAllTextAsync(hair + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=C:\\Downloads\\PixelPeach_Hair_Set.zip\r\n");

        var library = (await _indexer.IndexAsync(_paths)).Library;
        var all = await _files.ListAsync(library.Id);

        var stored = all.Single(f => f.RelativePath == "ribbon ponytail.package");
        Assert.Equal(new ZoneInfo(null, @"C:\Downloads\PixelPeach_Hair_Set.zip"), stored.Zone);
        Assert.Null(all.Single(f => f.RelativePath == "sofa.package").Zone);

        // And the detector reads it from the index.
        var match = CreatorDetector.Detect([new CreatorInput(stored.RelativePath, stored.Zone)])[0];
        Assert.Equal("PixelPeach", match?.Name);
    }
}
