using System.Collections.ObjectModel;
using System.Collections.Specialized;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Tests;

public sealed class CollectionSyncTests
{
    private sealed record Box(string Name);

    private static readonly Box A = new("a"), B = new("b"), C = new("c"), D = new("d");

    [Theory]
    [InlineData("abc", "abc", 0)]   // nothing to do
    [InlineData("abc", "ac", 1)]    // one removal
    [InlineData("ac", "abc", 1)]    // one insert
    [InlineData("abc", "cab", 1)]   // reordered: one move
    [InlineData("abc", "d", 4)]     // all different
    [InlineData("", "abc", 3)]
    public void SyncTo_EndsEqual_WithFewChanges(string from, string to, int changes)
    {
        var target = new ObservableCollection<Box>(Boxes(from));
        var events = 0;
        target.CollectionChanged += (_, e) =>
        {
            Assert.NotEqual(NotifyCollectionChangedAction.Reset, e.Action); // a reset would rebuild every row's controls
            events++;
        };

        target.SyncTo(Boxes(to));

        Assert.Equal(Boxes(to), target, ReferenceEqualityComparer.Instance);
        Assert.Equal(changes, events);
    }

    [Theory]
    [InlineData("abc", "abc", 0)]
    [InlineData("abc", "ac", 1)]
    [InlineData("abc", "bca", 1)]       // the first item moves to the end: one kept item out of order
    [InlineData("abcdef", "defabc", 3)] // a block of three moves past three others
    [InlineData("abc", "d", 4)]
    public void EditCount_CountsRemovalsInsertsAndReorders(string from, string to, int edits)
    {
        var items = "abcdef".ToDictionary(c => c, c => new object());
        Assert.Equal(edits, CollectionSync.EditCount([.. from.Select(c => items[c])], [.. to.Select(c => items.GetValueOrDefault(c) ?? new object())]));
    }

    [Fact]
    public void SyncTo_MatchesByReference_NotByValue()
    {
        var target = new ObservableCollection<Box>([A]);

        target.SyncTo([new Box("a")]); // equal by value, but a different object

        Assert.NotSame(A, Assert.Single(target));
    }

    private static List<Box> Boxes(string names) => [.. names.Select(n => new[] { A, B, C, D }.Single(b => b.Name == n.ToString()))];
}
