using SimsModManager.Core.Game;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Game;

public sealed class GameFolderTests
{
    [Theory]
    [InlineData("PackedFile *.package", 0)]
    [InlineData("Priority 500\nPackedFile *.package\nPackedFile */*.package\nPackedFile */*/*.package", 2)]
    [InlineData("PackedFile */*/*/*/*/*.package\r\nPackedFile */*.package", 5)]
    [InlineData("PackedFile *\\*\\*.package", 2)] // backslash separators count too
    [InlineData("", ResourceCfg.DefaultMaxPackageDepth)]
    [InlineData("garbage", ResourceCfg.DefaultMaxPackageDepth)]
    public void ParseMaxPackageDepth(string content, int expected) =>
        Assert.Equal(expected, ResourceCfg.ParseMaxPackageDepth(content));

    [Theory]
    [InlineData(@"C:\Users\x\Documents\Electronic Arts\The Sims 4\Mods", @"C:\Users\x\Documents\Electronic Arts\The Sims 4")]
    [InlineData(@"C:\Users\x\Documents\Electronic Arts\The Sims 4\Mods\", @"C:\Users\x\Documents\Electronic Arts\The Sims 4")]
    [InlineData(@"C:\Users\x\Documents\Electronic Arts\The Sims 4", @"C:\Users\x\Documents\Electronic Arts\The Sims 4")]
    public void FromUserSelection_AcceptsRootOrModsFolder(string selected, string expectedRoot) =>
        Assert.Equal(expectedRoot, GamePaths.FromUserSelection(selected).Root);

    [Fact]
    public void HasModsFolder_OnlyWhenModsExists()
    {
        using var temp = new TempDirectory();
        var paths = new GamePaths(temp.Path);
        Assert.False(paths.HasModsFolder());

        Directory.CreateDirectory(paths.Mods);
        Assert.True(paths.HasModsFolder());
    }

    [Fact]
    public void Paths_AreDerivedFromRoot()
    {
        var paths = new GamePaths(@"D:\Sandbox\The Sims 4");
        Assert.Equal(@"D:\Sandbox\The Sims 4\Mods", paths.Mods);
        Assert.Equal(@"D:\Sandbox\The Sims 4\Mods\Resource.cfg", paths.ResourceCfg);
        Assert.Equal(@"D:\Sandbox\The Sims 4\Tray", paths.Tray);
    }
}
