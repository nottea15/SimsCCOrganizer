using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Tests;

/// <summary>
/// The organize preview's tree controls (user feedback: "expand all and collapse all"): Expand all, Collapse all,
/// and "Keep Before and After in step". On hand-built trees, so no scan or plan is needed.
/// </summary>
public sealed class PlanTreeExpandTests
{
    private static string[] Lines(PlanTreeViewModel tree) =>
        [.. tree.Rows.Select(r => $"{new string(' ', r.Depth * 2)}{r.Chevron}{r.Name}")];

    private static PlanTreeNode Folder(string name, params PlanTreeNode[] children)
    {
        var node = new PlanTreeNode(name, TreeIcon.Folder);
        node.Children.AddRange(children);
        return node;
    }

    private static PlanTreeNode File(string name) => new(name, TreeIcon.File);

    /// <summary>Mods\CAS\simsTrouble\top.package, Mods\CAS\Unknown\x.package, Mods\BB\sofa.package.</summary>
    private static PlanTreeNode Mods() =>
        Folder("Mods",
            Folder("CAS", Folder("simsTrouble", File("top.package")), Folder("Unknown", File("x.package"))),
            Folder("BB", File("sofa.package")));

    [Fact]
    public void ExpandAll_OpensEveryFolder_AndCollapseAll_LeavesOnlyTheRootOpen()
    {
        var tree = new PlanTreeViewModel();
        tree.Load([Mods()]);
        Assert.Equal(["▾Mods", "  ▾CAS", "    ▸simsTrouble", "    ▸Unknown", "  ▾BB", "    sofa.package"], Lines(tree));

        tree.ExpandAll();

        Assert.Equal(
        [
            "▾Mods", "  ▾CAS", "    ▾simsTrouble", "      top.package", "    ▾Unknown", "      x.package", "  ▾BB", "    sofa.package",
        ],
        Lines(tree));

        tree.CollapseAll();

        Assert.Equal(["▾Mods", "  ▸CAS", "  ▸BB"], Lines(tree));
    }

    [Fact]
    public void KeepInStep_OpensTheSamePathOnTheOtherSide_ItsParentsToo()
    {
        var before = new PlanTreeViewModel();
        var after = new PlanTreeViewModel();
        before.Load([Mods()]);
        after.Load([Mods()]);
        after.CollapseAll();
        before.FolderToggled = after.SetOpen;

        before.Rows.Single(r => r.Name == "simsTrouble").ToggleCommand.Execute(null);

        Assert.Equal(["▾Mods", "  ▾CAS", "    ▾simsTrouble", "      top.package", "    ▸Unknown", "  ▸BB"], Lines(after));

        before.Rows.Single(r => r.Name == "CAS").ToggleCommand.Execute(null);

        Assert.Equal(["▾Mods", "  ▸CAS", "  ▸BB"], Lines(after));
    }

    [Fact]
    public void KeepInStep_IgnoresAPathTheOtherTreeDoesntHave()
    {
        var tree = new PlanTreeViewModel();
        tree.Load([Mods()]);
        var before = Lines(tree);

        tree.SetOpen(@"Mods\Create-a-Sim", open: true);
        tree.SetOpen(@"Mods\BB\sofa.package", open: true);

        Assert.Equal(before, Lines(tree));
    }
}
