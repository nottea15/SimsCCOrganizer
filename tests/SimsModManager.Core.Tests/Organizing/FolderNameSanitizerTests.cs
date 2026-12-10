using SimsModManager.Core.Organizing;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>Any text (a creator's name, a custom pattern's words) made safe as one Windows folder name.</summary>
public sealed class FolderNameSanitizerTests
{
    [Theory]
    [InlineData("simsTrouble", "simsTrouble")]
    [InlineData("Velvet CC", "Velvet CC")]
    [InlineData("Build/Buy", "Build-Buy")]        // separators become a dash, so words stay apart
    [InlineData(@"Pixel\Peach", "Pixel-Peach")]
    [InlineData("Re: Sims", "Re- Sims")]
    [InlineData("pipe|name", "pipe-name")]
    [InlineData("What?", "What")]                 // the rest just go
    [InlineData("Star*", "Star")]
    [InlineData("\"Quoted\"", "Quoted")]
    [InlineData("<tag>", "tag")]
    [InlineData("tab\tname", "tab name")]         // control characters
    [InlineData("  spaced   out  ", "spaced out")]
    [InlineData("trailing...", "trailing")]       // Windows drops trailing dots and spaces, so two names would collide
    [InlineData("trailing. . ", "trailing")]
    [InlineData("Sentate's", "Sentate's")]
    [InlineData("felixandre.house", "felixandre.house")]
    [InlineData("Мишка", "Мишка")]
    [InlineData("_Unknown Creator", "_Unknown Creator")]
    public void Sanitize(string name, string expected) => Assert.Equal(expected, FolderNameSanitizer.Sanitize(name));

    [Theory]
    [InlineData("CON", "CON_")]                   // device names can't be folders, whatever the case
    [InlineData("nul", "nul_")]
    [InlineData("Com1", "Com1_")]
    [InlineData("LPT9", "LPT9_")]
    [InlineData("AUX.txt", "AUX_.txt")]           // not even with an extension
    [InlineData("CON ", "CON_")]
    [InlineData("CONSOLE", "CONSOLE")]
    [InlineData("COM10", "COM10")]
    public void ReservedNames(string name, string expected) => Assert.Equal(expected, FolderNameSanitizer.Sanitize(name));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("???")]
    [InlineData("...")]
    [InlineData("/")]
    public void NothingUsable(string name) => Assert.Null(FolderNameSanitizer.Sanitize(name));

    [Fact]
    public void LongNames_AreCut()
    {
        var name = FolderNameSanitizer.Sanitize(new string('a', 100));

        Assert.Equal(FolderNameSanitizer.MaxLength, name?.Length);
    }

    [Fact]
    public void ACut_NeverSplitsACharacter()
    {
        // The emoji is two UTF-16 units and would straddle the limit.
        var name = FolderNameSanitizer.Sanitize(new string('a', FolderNameSanitizer.MaxLength - 1) + "😀b");

        Assert.Equal(new string('a', FolderNameSanitizer.MaxLength - 1), name);
    }

    [Fact]
    public void ACut_DoesNotLeaveATrailingSpace() =>
        Assert.Equal(new string('a', FolderNameSanitizer.MaxLength - 1), FolderNameSanitizer.Sanitize(new string('a', FolderNameSanitizer.MaxLength - 1) + " bcd"));

    [Fact]
    public void ComposedAndDecomposedAccents_GiveOneName() =>
        Assert.Equal(FolderNameSanitizer.Sanitize("Renée"), FolderNameSanitizer.Sanitize("Renée"));
}
