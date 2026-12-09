using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Thumbnails;
using SimsModManager.TestKit;
using static SimsModManager.App.Tests.TestItems;

namespace SimsModManager.App.Tests.Headless;

/// <summary>
/// Thumbnail decoding, the in-memory cache and card loading. These need real bitmaps, so they run in the
/// headless Avalonia session.
/// </summary>
[Collection("Avalonia")]
public sealed class ThumbnailTests(AvaloniaSession avalonia) : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private string ModsFolder => _temp.Combine("Mods");

    private async Task<LibraryItem> PackageWithThumbnailAsync(string name, string? hash = null)
    {
        await new PackageBuilder().AddCasPart(bodyType: 2, thumbnail: TestImages.Png(300, 200, 240, 107, 168))
            .SaveAsync(Path.Combine(ModsFolder, name));
        return Item(name, mods: ModsFolder, contentHash: hash);
    }

    private ThumbnailCache CreateCache(int maxEntries = ThumbnailCache.Capacity) =>
        new(new ThumbnailStore(_temp.Combine("thumbs")), NullLogger<ThumbnailCache>.Instance) { MaxEntries = maxEntries };

    [Fact]
    public Task Acquire_DecodesAtTheAskedWidth_AndSharesTheBitmap() => avalonia.RunAsync(async () =>
    {
        using var cache = CreateCache();
        var item = await PackageWithThumbnailAsync("hair.package", hash: "AB12");

        using var first = await cache.AcquireAsync(item, 150, CancellationToken.None);
        using var second = await cache.AcquireAsync(item, 150, CancellationToken.None);

        Assert.NotNull(first);
        Assert.Equal(150, first.Bitmap.PixelSize.Width);
        Assert.Equal(100, first.Bitmap.PixelSize.Height); // aspect ratio kept
        Assert.Same(first.Bitmap, second?.Bitmap);
        Assert.Equal(1, cache.Count);
        Assert.True(File.Exists(Path.Combine(_temp.Combine("thumbs"), $"v{ThumbnailStore.FormatVersion}-AB12.img")));
    });

    [Fact]
    public Task NoThumbnail_OrCorruptFile_GivesNull() => avalonia.RunAsync(async () =>
    {
        using var cache = CreateCache();
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(Path.Combine(ModsFolder, "plain.package"));
        await File.WriteAllBytesAsync(Path.Combine(ModsFolder, "broken.package"), [1, 2, 3]);

        Assert.Null(await cache.AcquireAsync(Item("plain.package", mods: ModsFolder), 150, CancellationToken.None));
        Assert.Null(await cache.AcquireAsync(Item("broken.package", mods: ModsFolder), 150, CancellationToken.None));
        Assert.Equal(0, cache.Count);
    });

    [Fact]
    public Task Eviction_DropsTheOldestUnleasedBitmap_NeverALeasedOne() => avalonia.RunAsync(async () =>
    {
        using var cache = CreateCache(maxEntries: 2);
        var a = await PackageWithThumbnailAsync("a.package");
        var b = await PackageWithThumbnailAsync("b.package");
        var c = await PackageWithThumbnailAsync("c.package");

        var leaseA = await cache.AcquireAsync(a, 64, CancellationToken.None);
        (await cache.AcquireAsync(b, 64, CancellationToken.None))?.Dispose();
        using var leaseC = await cache.AcquireAsync(c, 64, CancellationToken.None);

        // A is the oldest but still on screen; B goes.
        Assert.Equal(2, cache.Count);
        Assert.NotNull(leaseA);
        Assert.Equal(64, leaseA.Bitmap.PixelSize.Width); // not disposed: still readable

        leaseA.Dispose();
        leaseA.Dispose(); // giving a lease back twice is harmless
        Assert.Equal(2, cache.Count);
        var again = await cache.AcquireAsync(b, 64, CancellationToken.None); // reloaded, evicting A now
        again?.Dispose();
        Assert.Equal(2, cache.Count);
    });

    [Fact]
    public Task Acquire_WhenCancelled_Throws() => avalonia.RunAsync(async () =>
    {
        using var cache = CreateCache();
        var item = await PackageWithThumbnailAsync("hair.package");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.AcquireAsync(item, 64, new CancellationToken(canceled: true)));
    });

    [Fact]
    public Task Details_ANewerSelection_WinsOverALateHero() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await harness.Database.InitializeAsync();
        using var cache = CreateCache(maxEntries: 0); // a bitmap given back is dropped at once
        var first = await PackageWithThumbnailAsync("first.package");
        var second = await PackageWithThumbnailAsync("second.package");
        var late = new TaskCompletionSource<ThumbnailLease?>();
        var requested = new TaskCompletionSource();
        var thumbnails = Substitute.For<IThumbnailCache>();
        thumbnails.AcquireAsync(first, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            requested.TrySetResult();
            return late.Task;
        });
        thumbnails.AcquireAsync(second, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => cache.AcquireAsync(second, 64, CancellationToken.None));
        using var details = new DetailsViewModel(
            harness.Files, thumbnails, Substitute.For<ISystemShell>(), TimeProvider.System, NullLogger<DetailsViewModel>.Instance);

        details.Show([first]);
        var firstLoad = details.Loading;
        await requested.Task; // the first load is now waiting for its image
        details.Show([second]);
        await details.Loading;
        var secondHero = details.Hero;
        late.SetResult(await cache.AcquireAsync(first, 64, CancellationToken.None)); // the first one's image arrives late
        await firstLoad;

        Assert.Same(second, details.Item);
        Assert.NotNull(secondHero);
        Assert.Same(secondHero, details.Hero);
        Assert.Equal(1, cache.Count); // the late lease was given back; only the shown image is held
    });

    [Fact]
    public Task Card_LoadsWhileOnScreen_AndGivesTheLeaseBack() => avalonia.RunAsync(async () =>
    {
        using var cache = CreateCache(maxEntries: 0); // anything unleased is dropped at once
        var item = await PackageWithThumbnailAsync("hair.package");
        var card = new CardViewModel(item, new LibraryViewModel(cache, Substitute.For<ISystemShell>(), TimeProvider.System), cache);

        card.Realize();
        card.Realize(); // also in a new row during a rebuild
        await card.Loading;
        Assert.True(card.HasThumbnail);

        card.Unrealize(); // the old row goes: still shown in the new one
        Assert.True(card.HasThumbnail);
        Assert.Equal(1, cache.Count);

        card.Unrealize();
        Assert.False(card.HasThumbnail);
        Assert.Equal(0, cache.Count);
    });

    [Fact]
    public Task Card_ScrolledAwayWhileLoading_ReturnsTheLateLease() => avalonia.RunAsync(async () =>
    {
        using var cache = CreateCache(maxEntries: 0);
        var item = await PackageWithThumbnailAsync("hair.package");
        var pending = new TaskCompletionSource<ThumbnailLease?>();
        var thumbnails = Substitute.For<IThumbnailCache>();
        thumbnails.AcquireAsync(item, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        var card = new CardViewModel(item, new LibraryViewModel(thumbnails, Substitute.For<ISystemShell>(), TimeProvider.System), thumbnails);

        card.Realize();
        card.Unrealize();
        pending.SetResult(await cache.AcquireAsync(item, 64, CancellationToken.None)); // arrives after it left
        await card.Loading;

        Assert.False(card.HasThumbnail);
        Assert.Equal(0, cache.Count); // the lease was given back, so the bitmap could go
    });
}
