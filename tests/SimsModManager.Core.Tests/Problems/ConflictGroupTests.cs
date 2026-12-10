using SimsModManager.Core.Data;
using SimsModManager.Core.Problems;
using SimsModManager.Core.Tests.Operations;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Problems;

public sealed class ConflictGroupTests : IDisposable
{
    private readonly JournalFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task Conflicts_AreGroupedByFiles_AndANotAProblemSurvivesAMove()
    {
        await _f.Database.InitializeAsync();
        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(shared).SaveAsync(_f.Mods("neon_set01.package"));
        await new PackageBuilder().AddObject(shared).AddClip().SaveAsync(_f.Mods("neon_set02.package"));
        await _f.RescanAsync();

        var group = Assert.Single(ConflictGroup.FromConflicts(await _f.Files.GetConflictsAsync(_f.Library.Id)));
        Assert.Equal(4, group.Keys.Count); // definition, catalog, tuning, thumbnail: one row, not four
        Assert.Equal("NEON_SET01.PACKAGE|NEON_SET02.PACKAGE", group.NamesKey);

        var problems = new ProblemRepository(_f.Database);
        await problems.DismissConflictAsync(_f.Library.Id, group.NamesKey, DateTime.UtcNow);
        await problems.DismissConflictAsync(_f.Library.Id, group.NamesKey, DateTime.UtcNow); // twice is fine

        // Moved into a folder (as Organize would): same names, so still dismissed.
        Directory.CreateDirectory(_f.Mods("Build-Buy"));
        File.Move(_f.Mods("neon_set01.package"), _f.Mods(@"Build-Buy\neon_set01.package")); // test-only shuffling in the temp folder
        await _f.RescanAsync();
        var moved = Assert.Single(ConflictGroup.FromConflicts(await _f.Files.GetConflictsAsync(_f.Library.Id)));
        Assert.Contains(moved.NamesKey, await problems.GetDismissedConflictsAsync(_f.Library.Id));

        await problems.RestoreConflictAsync(_f.Library.Id, group.NamesKey);
        Assert.Empty(await problems.GetDismissedConflictsAsync(_f.Library.Id));
    }
}
