using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Tests.Organizing;

public sealed class OrganizeItemTests
{
    private static IndexedFile File(string path, bool disabled = false, long id = 0) => new(
        id, path, 100, DateTime.UnixEpoch, FileKind.Package, path.Count(c => c == '\\'), null,
        FileClassification.Of(Category.BuildBuy), FileProblems.None, null, null, DateTime.UnixEpoch, disabled);

    [Fact]
    public void FromLibrary_KeepsEnabledFiles_WithConfidentCreatorsOnly()
    {
        var items = OrganizeItem.FromLibrary(
        [
            File(@"x\simsTrouble_Sofa.package"),
            File(@"y\simsTrouble_Lamp.package"),
            File(@"z\simsTrouble_Chair.package", disabled: true), // still counts for detection, but isn't organized
            File("sofa.package"),
        ],
        CreatorRuleSet.Empty);

        Assert.Equal(
            [(@"x\simsTrouble_Sofa.package", "simsTrouble"), (@"y\simsTrouble_Lamp.package", "simsTrouble"), ("sofa.package", null)],
            items.Select(i => (i.RelativePath, i.Creator)));
    }

    [Fact]
    public void FromLibrary_UsesTheUsersRules()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Folder, "Sundae Sets", "SunnySundae")], []);

        var item = Assert.Single(OrganizeItem.FromLibrary([File(@"Sundae Sets\BohoMirror.package")], rules));

        Assert.Equal("SunnySundae", item.Creator);
    }

    [Fact]
    public void FromLibrary_MarksFilesLockedOnTheirOwn_AndByTheirFolder()
    {
        var items = OrganizeItem.FromLibrary(
            [File(@"MCCC\mc_cmd_center.package", id: 1), File("lamp.package", id: 2), File("sofa.package", id: 3)],
            CreatorRuleSet.Empty,
            new LockSet(["mccc"], [2]));

        Assert.Equal([true, true, false], items.Select(i => i.Locked));
    }
}
