using System.Collections.Frozen;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Tests.Classification;

public sealed class ClassifierTests
{
    private static PackageSummary Summary(Dictionary<uint, int> counts, Dictionary<int, int>? bodyTypes = null) =>
        new(counts.Values.Sum(), counts.ToFrozenDictionary(), [], (bodyTypes ?? []).ToFrozenDictionary());

    [Fact]
    public void CasPart_WithHairBodyType_IsCreateASimHair()
    {
        var result = Classifier.Classify(FileKind.Package,
            Summary(new() { [ResourceTypes.CasPart] = 12, [ResourceTypes.CasPartThumbnail] = 12 }, new() { [2] = 12 }));

        Assert.Equal(Category.CreateASim, result.Category);
        Assert.Equal(CasSubcategory.Hair, result.CasSubcategory);
        Assert.Equal(ClassificationHints.None, result.Hints);
    }

    [Fact]
    public void CasPart_UsesMostCommonBodyType()
    {
        var result = Classifier.Classify(FileKind.Package,
            Summary(new() { [ResourceTypes.CasPart] = 8 }, new() { [6] = 2, [7] = 6 }));

        Assert.Equal(CasSubcategory.Bottom, result.CasSubcategory);
    }

    [Fact]
    public void CasPart_UnreadableBodyType_IsCreateASimOther()
    {
        var result = Classifier.Classify(FileKind.Package, Summary(new() { [ResourceTypes.CasPart] = 3 }));

        Assert.Equal(Category.CreateASim, result.Category);
        Assert.Equal(CasSubcategory.Other, result.CasSubcategory);
    }

    [Fact]
    public void ObjectWithItsTuning_IsBuildBuy_NotMixed()
    {
        var result = Classifier.Classify(FileKind.Package, Summary(new()
        {
            [ResourceTypes.ObjectDefinition] = 1,
            [ResourceTypes.ObjectCatalog] = 1,
            [0xB61DE6B4] = 1, // ObjectTuning
        }));

        Assert.Equal(Category.BuildBuy, result.Category);
        Assert.Equal(ClassificationHints.None, result.Hints);
    }

    [Fact]
    public void TuningOnly_IsTuningMod()
    {
        var result = Classifier.Classify(FileKind.Package, Summary(new() { [0xE882D22F] = 4, [ResourceTypes.SimData] = 4 }));

        Assert.Equal(Category.Tuning, result.Category);
    }

    [Fact]
    public void ClipsOnly_IsPoseAnimation()
    {
        var result = Classifier.Classify(FileKind.Package, Summary(new() { [ResourceTypes.Clip] = 20, [ResourceTypes.StringTable] = 1 }));

        Assert.Equal(Category.PoseAnimation, result.Category);
    }

    [Fact]
    public void CasPlusTuning_IsFlaggedMixed()
    {
        var result = Classifier.Classify(FileKind.Package, Summary(new() { [ResourceTypes.CasPart] = 2, [0xE882D22F] = 1 }, new() { [6] = 2 }));

        Assert.Equal(Category.CreateASim, result.Category);
        Assert.True(result.Hints.HasFlag(ClassificationHints.Mixed));
    }

    [Fact]
    public void EmptyPackage_IsUnknownAndFlaggedEmpty()
    {
        var result = Classifier.Classify(FileKind.Package, Summary([]));

        Assert.Equal(Category.Unknown, result.Category);
        Assert.True(result.Hints.HasFlag(ClassificationHints.Empty));
    }

    [Fact]
    public void PackageWithoutSummary_IsCorrupt() =>
        Assert.Equal(Category.Corrupt, Classifier.Classify(FileKind.Package, null).Category);

    [Theory]
    [InlineData(FileKind.Script, Category.ScriptMod)]
    [InlineData(FileKind.TrayItem, Category.TrayItem)]
    [InlineData(FileKind.Archive, Category.Archive)]
    [InlineData(FileKind.Junk, Category.Junk)]
    [InlineData(FileKind.Config, Category.Config)]
    [InlineData(FileKind.Other, Category.Unknown)]
    public void NonPackageKinds(FileKind kind, Category expected) =>
        Assert.Equal(expected, Classifier.Classify(kind, null).Category);

    [Theory]
    [InlineData(2, CasSubcategory.Hair)]
    [InlineData(1, CasSubcategory.Hat)]
    [InlineData(5, CasSubcategory.FullBody)]
    [InlineData(8, CasSubcategory.Shoes)]
    [InlineData(10, CasSubcategory.Accessory)]
    [InlineData(28, CasSubcategory.FacialHair)]
    [InlineData(29, CasSubcategory.Makeup)]
    [InlineData(34, CasSubcategory.Eyebrows)]
    [InlineData(35, CasSubcategory.Eyes)]
    [InlineData(39, CasSubcategory.SkinDetail)]
    [InlineData(47, CasSubcategory.Tattoo)]
    [InlineData(300, CasSubcategory.Other)]
    public void BodyTypeMapping(int bodyType, CasSubcategory expected) =>
        Assert.Equal(expected, BodyTypes.ToSubcategory(bodyType));

    [Theory]
    [InlineData("hair.package", FileKind.Package)]
    [InlineData("MOD.TS4SCRIPT", FileKind.Script)]
    [InlineData("sim.trayitem", FileKind.TrayItem)]
    [InlineData("download.zip", FileKind.Archive)]
    [InlineData("Resource.cfg", FileKind.Config)]
    [InlineData("readme.txt", FileKind.Junk)]
    [InlineData("weird.bin", FileKind.Other)]
    public void FileKindFromExtension(string name, FileKind expected) =>
        Assert.Equal(expected, FileKinds.FromPath(name));
}
