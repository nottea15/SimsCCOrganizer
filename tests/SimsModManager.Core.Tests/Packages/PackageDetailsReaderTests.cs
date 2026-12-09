using SimsModManager.Core.Packages;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Packages;

public sealed class PackageDetailsReaderTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task CasTitle_ComesFromTheEnglishStringTable()
    {
        var path = _temp.Combine("hair.package");
        await new PackageBuilder()
            .AddStringTable(new Dictionary<uint, string> { [0xABCD] = "Haarschnitt" }, locale: 0x07) // German, listed first
            .AddCasPart(bodyType: 2, titleKey: 0xABCD)
            .AddStringTable(new Dictionary<uint, string> { [0xABCD] = "  Wavy Bob Hair " })
            .SaveAsync(path);

        Assert.Equal("Wavy Bob Hair", await PackageDetailsReader.ReadTitleAsync(path));
    }

    [Fact]
    public async Task CasTitle_FallsBackToAnyLanguage()
    {
        var path = _temp.Combine("hair.package");
        await new PackageBuilder()
            .AddCasPart(bodyType: 2, titleKey: 0x1234)
            .AddStringTable(new Dictionary<uint, string> { [0x1234] = "Coiffure" }, locale: 0x06)
            .SaveAsync(path);

        Assert.Equal("Coiffure", await PackageDetailsReader.ReadTitleAsync(path));
    }

    [Fact]
    public async Task ObjectTitle_ComesFromTheCatalogNameKey()
    {
        var path = _temp.Combine("sofa.package");
        await new PackageBuilder()
            .AddObject(nameKey: 0x5150FA)
            .AddStringTable(new Dictionary<uint, string> { [0x5150FA] = "Velvet Sofa" })
            .SaveAsync(path);

        Assert.Equal("Velvet Sofa", await PackageDetailsReader.ReadTitleAsync(path));
    }

    [Fact]
    public async Task NameKeyMissingFromTheStringTables_IsNoTitle()
    {
        var path = _temp.Combine("hair.package");
        await new PackageBuilder()
            .AddCasPart(bodyType: 2, titleKey: 0x1)
            .AddStringTable(new Dictionary<uint, string> { [0x2] = "Something else" })
            .SaveAsync(path);

        Assert.Null(await PackageDetailsReader.ReadTitleAsync(path));
    }

    [Fact]
    public async Task NoItem_IsNoTitle()
    {
        var path = _temp.Combine("tuning.package");
        await new PackageBuilder().AddTuning().AddStringTable(new Dictionary<uint, string> { [0x1] = "Text" }).SaveAsync(path);

        Assert.Null(await PackageDetailsReader.ReadTitleAsync(path));
    }

    [Fact]
    public async Task TranslucentJpegThumbnail_BecomesPng()
    {
        var path = _temp.Combine("hair.package");
        await new PackageBuilder().AddCasPart(bodyType: 2, thumbnail: TestImages.TranslucentJpeg(32, 32, 240, 107, 168)).SaveAsync(path);

        var image = await PackageDetailsReader.ReadThumbnailAsync(path);

        Assert.NotNull(image);
        Assert.True(ImageFormat.IsPng(image));
        Assert.True(ImageFormat.IsComplete(image));
    }

    [Fact]
    public async Task HugeThumbnail_IsRefused_BeforeAnythingDecodesIt()
    {
        // Small in bytes, enormous in pixels: decoding it would need far more memory than the file suggests.
        var path = _temp.Combine("huge.package");
        await new PackageBuilder().AddObject(thumbnail: TestImages.Png(PackageDetailsReader.MaxThumbnailSide + 1, 1, 0, 0, 0)).SaveAsync(path);

        Assert.Null(await PackageDetailsReader.ReadThumbnailAsync(path));
    }

    [Fact]
    public async Task PngThumbnail_IsReturnedAsIs()
    {
        var png = TestImages.Png(16, 16, 76, 141, 246);
        var path = _temp.Combine("sofa.package");
        await new PackageBuilder().AddObject(thumbnail: png).SaveAsync(path);

        Assert.Equal(png, await PackageDetailsReader.ReadThumbnailAsync(path));
    }

    [Fact]
    public async Task Thumbnail_OfTheFirstItem_LargestFirst()
    {
        var instance = PackageBuilder.NextInstance();
        var small = TestImages.Png(8, 8, 1, 1, 1);
        var large = TestImages.Png(64, 64, 2, 2, 2);
        var path = _temp.Combine("hair.package");
        await new PackageBuilder()
            .AddCasPart(bodyType: 2, instance: instance, thumbnail: small)
            .Add(ResourceTypes.CasPartThumbnail, 1, instance, large) // same item, another size (group)
            .Add(ResourceTypes.CasPartThumbnail, 0, PackageBuilder.NextInstance(), TestImages.Png(128, 128, 3, 3, 3)) // another item
            .SaveAsync(path);

        Assert.Equal(large, await PackageDetailsReader.ReadThumbnailAsync(path));
    }

    [Fact]
    public async Task NoThumbnail_IsNull()
    {
        var path = _temp.Combine("tuning.package");
        await new PackageBuilder().AddTuning().SaveAsync(path);

        Assert.Null(await PackageDetailsReader.ReadThumbnailAsync(path));
    }

    [Fact]
    public async Task CorruptPackage_Throws()
    {
        var path = _temp.Combine("broken.package");
        await File.WriteAllTextAsync(path, "not a package");

        await Assert.ThrowsAnyAsync<Exception>(() => PackageDetailsReader.ReadTitleAsync(path));
        await Assert.ThrowsAnyAsync<Exception>(() => PackageDetailsReader.ReadThumbnailAsync(path));
    }
}
