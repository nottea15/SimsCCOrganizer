using SimsModManager.Core.Packages;
using SimsModManager.Core.Thumbnails;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Thumbnails;

public sealed class ThumbnailStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ThumbnailStore _store;
    private readonly string _package;

    public ThumbnailStoreTests()
    {
        _store = new ThumbnailStore(_temp.Combine("thumbs"));
        _package = _temp.Combine("Mods", "hair.package");
    }

    public void Dispose() => _temp.Dispose();

    private Task SaveHairAsync(byte r) =>
        new PackageBuilder().AddCasPart(bodyType: 2, thumbnail: TestImages.Png(16, 16, r, 0, 0)).SaveAsync(_package);

    [Fact]
    public async Task SecondRequest_ComesFromTheCache_WithoutOpeningThePackage()
    {
        await SaveHairAsync(r: 10);
        var first = await _store.GetAsync(_package, "hash1");

        // Different content on disk, same hash: only a cache hit can still return the first image.
        await SaveHairAsync(r: 200);
        var second = await _store.GetAsync(_package, "hash1");

        Assert.NotNull(first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task NewHash_IsExtractedAgain()
    {
        await SaveHairAsync(r: 10);
        var first = await _store.GetAsync(_package, "hash1");
        await SaveHairAsync(r: 200);

        var edited = await _store.GetAsync(_package, "hash2");

        Assert.NotNull(edited);
        Assert.NotEqual(first, edited);
    }

    [Fact]
    public async Task PackageWithoutThumbnail_IsRemembered()
    {
        await new PackageBuilder().AddTuning().SaveAsync(_package);
        Assert.Null(await _store.GetAsync(_package, "hash1"));

        await SaveHairAsync(r: 10); // now it has one, but the hash says it's the same file
        Assert.Null(await _store.GetAsync(_package, "hash1"));
    }

    [Fact]
    public async Task WithoutAHash_NothingIsCached()
    {
        await SaveHairAsync(r: 10);

        Assert.NotNull(await _store.GetAsync(_package, contentHash: null));
        Assert.False(Directory.Exists(_store.Folder) && Directory.EnumerateFileSystemEntries(_store.Folder).Any());
    }

    [Fact]
    public async Task CacheFileCutShort_IsRecreated()
    {
        await SaveHairAsync(r: 10);
        var image = await _store.GetAsync(_package, "hash1");
        Assert.NotNull(image);

        var cached = Assert.Single(Directory.GetFiles(_store.Folder));
        await File.WriteAllBytesAsync(cached, image.AsSpan(0, image.Length / 2).ToArray());

        var again = await _store.GetAsync(_package, "hash1");
        Assert.Equal(image, again);
        Assert.True(ImageFormat.IsComplete(await File.ReadAllBytesAsync(cached)));
    }

    [Fact]
    public async Task UnreadableCacheFile_FallsBackToThePackage()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // the deny rule below is a Windows ACL
        }

        await SaveHairAsync(r: 10);
        // A cache file we may not read: File.ReadAllBytes throws UnauthorizedAccessException, not IOException.
        var cacheFile = new FileInfo(_temp.Combine("thumbs", $"v{ThumbnailStore.FormatVersion}-AB.img"));
        Directory.CreateDirectory(_temp.Combine("thumbs"));
        await File.WriteAllBytesAsync(cacheFile.FullName, TestImages.Png(4, 4, 1, 2, 3));
        var acl = cacheFile.GetAccessControl();
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("No current Windows user.");
        acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
            me, System.Security.AccessControl.FileSystemRights.ReadData, System.Security.AccessControl.AccessControlType.Deny));
        cacheFile.SetAccessControl(acl);

        var bytes = await _store.GetAsync(_package, "AB", CancellationToken.None);

        Assert.NotNull(bytes);
        Assert.True(ImageFormat.IsPng(bytes));
    }

    [Fact]
    public async Task UnreadablePackage_IsNull_AndNotRemembered()
    {
        Directory.CreateDirectory(_temp.Combine("Mods"));
        await File.WriteAllTextAsync(_package, "not a package");
        Assert.Null(await _store.GetAsync(_package, "hash1"));

        await SaveHairAsync(r: 10); // e.g. it was locked by another program and is fine now
        Assert.NotNull(await _store.GetAsync(_package, "hash1"));
    }

    [Fact]
    public async Task Cancellation_IsNotSwallowed()
    {
        await SaveHairAsync(r: 10);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _store.GetAsync(_package, "hash1", new CancellationToken(canceled: true)));
    }
}
