using SimsModManager.Core.Creators;

namespace SimsModManager.Core.Tests.Creators;

public sealed class CreatorGuesserTests
{
    [Theory]
    [InlineData(@"CAS\Hair\simsTrouble_WavyBob_Hair_AllAges.package", "simsTrouble")]
    [InlineData("Simpliciaty-Hair-Oleander.package", "Simpliciaty")]
    [InlineData("Peacemaker - Long Bob.package", "Peacemaker")]
    [InlineData("TURBODRIVER_WickedWhims_Scripts.ts4script", "TURBODRIVER")]
    [InlineData("littlemssam_LMCS_Core.package", "littlemssam")]
    [InlineData("Sentate's_Sofa.package", "Sentate's")]
    [InlineData("Мишка_Платье.package", "Мишка")] // non-Latin names are names too
    [InlineData("felixandre.house_Sofa.package", "felixandre.house")]
    public void FileNamePrefix_IsTheGuess(string path, string creator)
    {
        var guess = CreatorGuesser.Guess(path);

        Assert.NotNull(guess);
        Assert.Equal(creator, guess.Name);
        Assert.Equal(CreatorEvidence.FileNamePrefix, guess.Evidence);
    }

    [Theory]
    [InlineData("[Peacemaker] Long Bob.package", "Peacemaker")]
    [InlineData("(Kiara Zurk) Eyes.package", "Kiara Zurk")]
    [InlineData(@"Mods\[Okruee]_Hair_Wavy.package", "Okruee")]
    public void BracketTag_IsTheGuess(string path, string creator)
    {
        var guess = CreatorGuesser.Guess(path);

        Assert.NotNull(guess);
        Assert.Equal(creator, guess.Name);
        Assert.Equal(CreatorEvidence.BracketTag, guess.Evidence);
    }

    [Theory]
    [InlineData("hair_long_wavy.package")]          // a category word
    [InlineData("TS4_hair_long.package")]           // the game
    [InlineData("[TS4] Long Bob.package")]
    [InlineData("v2_sofa.package")]                 // a version
    [InlineData("2023_merged.package")]             // a year
    [InlineData("ab_sofa.package")]                 // too short to be a name
    [InlineData("WavyBobHair.package")]             // no separator
    [InlineData("Long Bob Hair.package")]           // spaces aren't separators
    [InlineData("_sofa.package")]
    [InlineData("Resource.cfg")]
    public void NoPlausibleCreator_IsNull(string path) => Assert.Null(CreatorGuesser.Guess(path));

    [Fact]
    public void Key_IgnoresCase()
    {
        var a = CreatorGuesser.Guess("simsTrouble_Bob.package");
        var b = CreatorGuesser.Guess("SIMSTROUBLE_Top.package");

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(a.Key, b.Key);
    }

    [Fact]
    public void ForwardSlashes_Work_Too() =>
        Assert.Equal("simsTrouble", CreatorGuesser.Guess("CAS/simsTrouble_Bob.package")?.Name);
}
