using SimsModManager.Core.Duplicates;
using SimsModManager.Core.Operations;
using static SimsModManager.Core.Tests.Duplicates.DuplicateRankingTests;

namespace SimsModManager.Core.Tests.Duplicates;

public sealed class DuplicatePlannerTests
{
    [Fact]
    public void Trash_TakesEveryFileButTheKeptOne_FromEachSet()
    {
        var keep = Indexed(@"Create-a-Sim\hair.package");
        var copy = Indexed(@"Downloads\hair (1).package");
        var off = Indexed(@"old\hair.package", disabled: true);
        var set = new DuplicateSet(DuplicateKind.ExactCopy, [keep, copy, off]);

        var plan = DuplicatePlanner.Trash([new DuplicateChoice(set, keep)]);

        Assert.Equal(OperationKind.Trash, plan.Kind);
        Assert.Equal([@"Mods\Downloads\hair (1).package", @"Mods_Disabled\old\hair.package"], plan.Steps.Select(s => s.Source));
        Assert.All(plan.Steps, s => Assert.Equal(StepAction.Trash, s.Action));
        Assert.Equal("Trashed 2 extra copies of hair", plan.Description);
    }

    [Fact]
    public void Trash_OverSeveralSets_SaysHowMany()
    {
        var a = Indexed("a.package");
        var b = Indexed("b.package");
        var c = Indexed("c.package");
        var d = Indexed("d.package");

        var plan = DuplicatePlanner.Trash([
            new DuplicateChoice(new DuplicateSet(DuplicateKind.ExactCopy, [a, b]), a),
            new DuplicateChoice(new DuplicateSet(DuplicateKind.OtherVersion, [c, d]), d),
        ]);

        Assert.Equal(["Mods\\b.package", "Mods\\c.package"], plan.Steps.Select(s => s.Source));
        Assert.Equal("Trashed 2 extra copies", plan.Description);
    }

    [Fact]
    public void Trash_RefusesAKeepFromAnotherSet_InsteadOfTrashingEveryCopy()
    {
        var a = Indexed("a.package");
        var b = Indexed("b.package");
        var stranger = Indexed("c.package");

        Assert.Throws<ArgumentException>(() =>
            DuplicatePlanner.Trash([new DuplicateChoice(new DuplicateSet(DuplicateKind.ExactCopy, [a, b]), stranger)]));
    }
}
