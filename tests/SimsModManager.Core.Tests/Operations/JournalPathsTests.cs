using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;

namespace SimsModManager.Core.Tests.Operations;

/// <summary>The journal's path guard: the Sims 4 folder for relative paths, the app's trash and merges folders for absolute ones.</summary>
public sealed class JournalPathsTests
{
    private static readonly string Base = Path.Combine(Path.GetTempPath(), "smm-paths");
    private readonly JournalPaths _paths = new(new GamePaths(Path.Combine(Base, "The Sims 4")), Path.Combine(Base, "trash"), Path.Combine(Base, "merges"));

    [Theory]
    [InlineData(@"Mods\a.package")]
    [InlineData(@"Tray\x.trayitem")]
    public void RelativePaths_ResolveUnderTheRoot(string stored) =>
        Assert.Equal(Path.Combine(Base, "The Sims 4", stored), _paths.Resolve(stored));

    [Fact]
    public void TheAppsOwnFolders_AreAllowed()
    {
        var trashed = Path.Combine(Base, "trash", "7", @"Mods\a.package");
        var staged = Path.Combine(Base, "merges", "abc", "merged.package");
        Assert.Equal(trashed, _paths.Resolve(trashed));
        Assert.Equal(staged, _paths.Resolve(staged));
    }

    [Theory]
    [InlineData(@"Mods\..\..\Windows\x.dll")]
    [InlineData(@"C:\Windows\x.dll")]
    [InlineData("merges-evil")]
    public void AnythingElse_IsRefused(string stored)
    {
        var path = stored == "merges-evil" ? Path.Combine(Base, "merges-evil", "x.package") : stored;
        Assert.Throws<InvalidOperationException>(() => _paths.Resolve(path));
    }

    [Fact]
    public void TheMergesFolderItself_NeverMoves() =>
        Assert.Throws<InvalidOperationException>(() => _paths.Resolve(Path.Combine(Base, "merges")));
}
