using SimsModManager.Core.Duplicates;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Tests.Operations;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Duplicates;

/// <summary>The Duplicates screen's sets, from a real scanned sandbox, and the trash batch that resolves them.</summary>
public sealed class DuplicateIndexTests : IDisposable
{
    private const uint ItemType = 0x0BADF00D; // any type: only the keys and the bytes matter here

    private readonly JournalFixture _f = new();

    public void Dispose() => _f.Dispose();

    private Task SaveAsync(string relative, ulong instance, byte version, bool withManifest = false)
    {
        var builder = new PackageBuilder()
            .Add(ItemType, 0, instance, [1, 2, 3, version])
            .Add(ItemType, 1, instance, [4, 5, 6]);
        if (withManifest)
        {
            builder.Add(ResourceTypes.S4sMergedPackageManifest, 0, 7, [version]);
        }

        return builder.SaveAsync(_f.Mods(relative));
    }

    private async Task<IReadOnlyList<DuplicateSet>> SetsAsync() => DuplicateFinder.Build(
        await _f.Files.GetDuplicatesAsync(_f.Library.Id), await _f.Files.GetSameResourceGroupsAsync(_f.Library.Id));

    [Fact]
    public async Task SameResources_DifferentBytes_IsAnotherVersion_AndExactCopiesStayExact()
    {
        await _f.Database.InitializeAsync();
        var cardigan = PackageBuilder.NextInstance();
        await SaveAsync(@"luxe\cardigan.package", cardigan, version: 1);
        await SaveAsync(@"luxe\cardigan_v2.package", cardigan, version: 2, withManifest: true); // tool metadata doesn't count
        var pantry = PackageBuilder.NextInstance();
        await SaveAsync(@"pantry.package", pantry, version: 1);
        File.Copy(_f.Mods("pantry.package"), _f.Mods("pantry (2).package"));
        await SaveAsync(@"other.package", PackageBuilder.NextInstance(), version: 1);
        await _f.RescanAsync();

        var sets = await SetsAsync();

        Assert.Equal(2, sets.Count);
        var exact = sets[0];
        Assert.Equal(DuplicateKind.ExactCopy, exact.Kind);
        Assert.Equal(["pantry (2).package", "pantry.package"], exact.Files.Select(f => f.RelativePath).Order());
        var version = sets[1];
        Assert.Equal(DuplicateKind.OtherVersion, version.Kind);
        Assert.Equal([@"luxe\cardigan.package", @"luxe\cardigan_v2.package"], version.Files.Select(f => f.RelativePath));
    }

    [Fact]
    public async Task AnExactCopyOfOneVersion_ShowsOnlyInTheVersionSet()
    {
        await _f.Database.InitializeAsync();
        var item = PackageBuilder.NextInstance();
        await SaveAsync("case.package", item, version: 1);
        File.Copy(_f.Mods("case.package"), _f.Mods("case (2).package"));
        await SaveAsync("case_old.package", item, version: 0);
        await _f.RescanAsync();

        var set = Assert.Single(await SetsAsync());

        Assert.Equal(DuplicateKind.OtherVersion, set.Kind);
        Assert.Equal(3, set.Files.Count);
    }

    [Fact]
    public async Task APackageWithFewerResources_IsNotAVersion()
    {
        await _f.Database.InitializeAsync();
        var item = PackageBuilder.NextInstance();
        await SaveAsync("full.package", item, version: 1);
        await new PackageBuilder().Add(ItemType, 0, item, [9]).SaveAsync(_f.Mods("part.package"));
        await _f.RescanAsync();

        Assert.Empty(await SetsAsync());
    }

    [Fact]
    public async Task TrashingTheExtras_ClearsTheSet_AndUndoBringsThemBack()
    {
        await _f.Database.InitializeAsync();
        await SaveAsync(@"Create-a-Sim\hair.package", PackageBuilder.NextInstance(), version: 1);
        Directory.CreateDirectory(_f.Mods("Downloads"));
        File.Copy(_f.Mods(@"Create-a-Sim\hair.package"), _f.Mods(@"Downloads\hair (1).package"));
        await _f.RescanAsync();
        var set = Assert.Single(await SetsAsync());

        var keep = DuplicateRanking.Pick(set.Files, KeepRule.OriginalName);
        var result = await _f.Journal.RunAsync(_f.Library, DuplicatePlanner.Trash([new DuplicateChoice(set, keep)]));

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.Equal(@"Create-a-Sim\hair.package", keep.RelativePath);
        Assert.False(File.Exists(_f.Mods(@"Downloads\hair (1).package")));
        Assert.Empty(await SetsAsync());

        await _f.Journal.UndoAsync(_f.Library, result.OperationId);
        Assert.True(File.Exists(_f.Mods(@"Downloads\hair (1).package")));
        Assert.Single(await SetsAsync());
    }
}
