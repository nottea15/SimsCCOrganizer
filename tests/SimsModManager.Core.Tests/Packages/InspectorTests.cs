using SimsModManager.Core.Packages;
using SimsModManager.Core.Scripts;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Packages;

public sealed class InspectorTests
{
    [Fact]
    public async Task PackageInspector_CountsResourcesAndReadsBodyTypes()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("hair.package");
        await new PackageBuilder().AddCasPart(bodyType: 2).AddCasPart(bodyType: 2).AddStringTable().SaveAsync(path);

        var summary = await PackageInspector.InspectAsync(path);

        Assert.Equal(5, summary.ResourceCount); // 2 CASP + 2 thumbnails + 1 STBL
        Assert.Equal(2, summary.CasPartCount);
        Assert.Equal(1, summary.CountOf(ResourceTypes.StringTable));
        Assert.Equal(2, summary.DominantBodyType);
        Assert.Equal(5, summary.Keys.Count);
    }

    [Fact]
    public async Task PackageInspector_SkipsOversizedCasPartBody()
    {
        // Regression (review finding): the body size comes from the untrusted index, so an absurd size must
        // not be read into memory. A valid CASP padded past the cap would parse fine; it must be skipped instead.
        using var temp = new TempDirectory();
        var path = temp.Combine("huge.package");
        var body = new byte[PackageInspector.MaxCasPartBytes + 1];
        CasPartWriter.Write(bodyType: 2).CopyTo(body, 0);
        await new PackageBuilder().Add(ResourceTypes.CasPart, 0, null, body).SaveAsync(path);

        var summary = await PackageInspector.InspectAsync(path);

        Assert.Equal(1, summary.CasPartCount);
        Assert.Empty(summary.BodyTypeCounts);
    }

    [Fact]
    public async Task PackageInspector_ThrowsOnNonDbpfFile()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("fake.package");
        await File.WriteAllTextAsync(path, "this is not a DBPF file at all");

        await Assert.ThrowsAnyAsync<Exception>(() => PackageInspector.InspectAsync(path));
    }

    [Fact]
    public void ScriptInspector_ListsTopLevelModules()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("mod.ts4script");
        ScriptBuilder.Save(path, "pixelpeach_hairphysics", "pixelpeach_common");

        var summary = ScriptInspector.Inspect(path);

        Assert.Equal(4, summary.EntryCount);
        Assert.Equal(["pixelpeach_common", "pixelpeach_hairphysics"], summary.TopLevelModules);
    }

    [Fact]
    public void ScriptInspector_ThrowsOnNonZip()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("broken.ts4script");
        File.WriteAllText(path, "not a zip");

        Assert.Throws<InvalidDataException>(() => ScriptInspector.Inspect(path));
    }
}
