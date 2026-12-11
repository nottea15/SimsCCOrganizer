using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Locking;

public sealed class LockSetTests
{
    private static readonly LockSet Locks = new([@"My Hair Collection", @"My Hair Collection\Long", "MCCC/", @"old\poses"], [7]);

    [Theory]
    [InlineData(@"My Hair Collection", @"My Hair Collection")]
    [InlineData(@"my hair collection\long\x", @"My Hair Collection")] // the outermost: the one to unlock
    [InlineData(@"MCCC", "MCCC")]
    [InlineData(@"old\poses\sub", @"old\poses")]
    [InlineData(@"old/poses", @"old\poses")]
    [InlineData(@"old", null)] // a parent of a locked folder isn't locked
    [InlineData(@"My Hair", null)] // a name that only starts like a locked one
    [InlineData(@"My Hair Collection 2", null)]
    [InlineData("", null)] // Mods itself
    public void FolderLocking_IsTheFolderOrOneAboveIt(string folder, string? expected) =>
        Assert.Equal(expected, Locks.FolderLocking(folder));

    [Fact]
    public void AFile_IsLockedOnItsOwn_OrByItsFolder()
    {
        Assert.True(Locks.IsLocked(7, "anywhere.package"));
        Assert.True(Locks.IsLocked(8, @"MCCC\mc_cmd_center.ts4script"));
        Assert.False(Locks.IsLocked(8, "MCCC.package")); // right in Mods, next to the folder
        Assert.Equal("MCCC", Locks.FolderHolding(@"mccc\a\b.package"));
        Assert.Null(Locks.FolderHolding("loose.package"));
    }

    [Fact]
    public void Folders_AreNormalized_AndTheSameFolderCountsOnce()
    {
        var locks = new LockSet([@"\a\b\", "a/b", "A\\B", "  ", ""], []);

        Assert.Equal([@"a\b"], locks.Folders);
        Assert.False(locks.IsEmpty);
        Assert.True(LockSet.Empty.IsEmpty);
    }

    [Fact]
    public void MissingFolders_AreTheOnesNotOnDisk()
    {
        using var temp = new TempDirectory();
        var paths = new GamePaths(temp.Combine("The Sims 4"));
        Directory.CreateDirectory(Path.Combine(paths.Mods, "here"));
        Directory.CreateDirectory(Path.Combine(paths.ModsDisabled, "disabled only")); // its files are locked through the mirror path

        Assert.Equal(["gone"], new LockSet(["here", "gone", "disabled only"], []).MissingFolders(paths));
    }
}
