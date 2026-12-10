using SimsModManager.Core.Creators;

namespace SimsModManager.Core.Tests.Creators;

/// <summary>Finding a name in a file, folder or archive name (the cases that used to cover CreatorGuesser).</summary>
public sealed class CreatorNamesTests
{
    [Theory]
    [InlineData("simsTrouble_WavyBob_Hair_AllAges", "simsTrouble")]
    [InlineData("Simpliciaty-Hair-Oleander", "Simpliciaty")]
    [InlineData("Peacemaker - Long Bob", "Peacemaker")]
    [InlineData("TURBODRIVER_WickedWhims_Scripts", "TURBODRIVER")]
    [InlineData("littlemssam_LMCS_Core", "littlemssam")]
    [InlineData("Sentate's_Sofa", "Sentate's")]
    [InlineData("Мишка_Платье", "Мишка")] // non-Latin names are names too
    [InlineData("felixandre.house_Sofa", "felixandre.house")]
    [InlineData("bbygyal123_montaysunglasses", "bbygyal123")]
    [InlineData("BEORN_OmarJeans_M", "BEORN")]
    public void FileNamePrefix(string fileName, string creator)
    {
        var found = CreatorNames.FromFileName(fileName);

        Assert.NotNull(found);
        Assert.Equal(creator, found.Value.Name);
        Assert.Equal(CreatorSignal.FileNamePrefix, found.Value.Signal);
    }

    [Theory]
    [InlineData("[Peacemaker] Long Bob", "Peacemaker")]
    [InlineData("(Kiara Zurk) Eyes", "Kiara Zurk")]
    [InlineData("[Okruee]_Hair_Wavy", "Okruee")]
    public void BracketTag(string fileName, string creator)
    {
        var found = CreatorNames.FromFileName(fileName);

        Assert.NotNull(found);
        Assert.Equal(creator, found.Value.Name);
        Assert.Equal(CreatorSignal.BracketTag, found.Value.Signal);
    }

    [Theory]
    [InlineData("BNX BXBF by BANK42n", "BANK42n")]
    [InlineData("Simple_Sofa_by_Pierisim", "Pierisim")]
    [InlineData("Wavy Bob - by Simpliciaty", "Simpliciaty")]
    public void ByLine(string fileName, string creator)
    {
        var found = CreatorNames.FromFileName(fileName);

        Assert.Equal((creator, CreatorSignal.ByLine), (found?.Name, found?.Signal));
    }

    [Fact]
    public void ByLine_OnlyAsItsOwnWord() => Assert.Null(CreatorNames.FromFileName("Lullaby Crib")); // "by" inside a word

    [Theory]
    [InlineData("MeganFoxtattoos_byOverkillsimmer", "Overkillsimmer")] // "by" glued to a capitalised name
    [InlineData("RitaOraTattooset_byOverkillsimmer", "Overkillsimmer")]
    public void ByLine_GluedToTheName(string fileName, string creator) =>
        Assert.Equal((creator, CreatorSignal.ByLine), (CreatorNames.FromFileName(fileName)?.Name, CreatorNames.FromFileName(fileName)?.Signal));

    [Fact]
    public void ByLine_GluedNeedsACapital() => Assert.Equal("Moonlit", CreatorNames.FromFileName("Moonlit_byzantine")?.Name);

    [Theory]
    [InlineData("!LittleMsSam_AutoEat", "LittleMsSam")]   // "!" and "~" sort a mod to the top of the folder
    [InlineData("!!!LittleMsSam_AutoEat", "LittleMsSam")]
    [InlineData("~Zero_Sofa", "Zero")]
    [InlineData("_Simpliciaty_Hair", "Simpliciaty")]
    [InlineData("- Peacemaker - Bob", "Peacemaker")]
    [InlineData("Simpliciaty._Hair", "Simpliciaty")]      // a dot before the separator isn't part of the name
    public void FileNamePrefix_IgnoresSymbolsAroundTheName(string fileName, string creator) =>
        Assert.Equal(creator, CreatorNames.FromFileName(fileName)?.Name);

    [Theory]
    [InlineData("ShakeProductions969", "ShakeProductions")]       // an item number glued to the name
    [InlineData("ShakeProductionsS072302", "ShakeProductions")]   // a letter and a number
    [InlineData("bbygyal123", "bbygyal")]                         // a stem only: the detector merges only when shared
    [InlineData("GCSAcc", "GCS")]                                 // a category word glued to the name
    [InlineData("GCSHat", "GCS")]
    [InlineData("GCSGloves", "GCS")]
    [InlineData("GCSOutfit", "GCS")]
    [InlineData("simsTrouble", null)]                             // nothing to take off
    [InlineData("Pierisim", null)]
    [InlineData("AB12", null)]                                    // the stem would be too short
    [InlineData("Hair2", null)]                                   // the stem is a word
    public void StemOf(string name, string? stem) => Assert.Equal(stem, CreatorNames.StemOf(name));
    [Theory]
    [InlineData("simkoosMorningRoutineMug", "simkoos")]
    [InlineData("hairBobWavy", null)]            // a topic word
    [InlineData("DiosaSimsCubanRingSet", null)]  // starts upper-case
    [InlineData("abCup", null)]                  // too short
    public void GluedName(string fileName, string? creator) =>
        Assert.Equal(creator, CreatorNames.FromGluedName(fileName)?.Name);

    [Theory]
    [InlineData("hair_long_wavy")]          // a category word
    [InlineData("TS4_hair_long")]           // the game
    [InlineData("[TS4] Long Bob")]
    [InlineData("v2_sofa")]                 // a version
    [InlineData("2023_merged")]             // a year
    [InlineData("ab_sofa")]                 // too short to be a name
    [InlineData("WavyBobHair")]             // no separator
    [InlineData("Long Bob Hair")]           // spaces aren't separators
    [InlineData("_sofa")]
    [InlineData("B-L-S_IMVU_Diamond Earrings")]
    [InlineData("Basicsuitset02JACKET")]
    [InlineData("CC_Pack_Hair")]
    [InlineData("TSR-GardeningFoyerPl4-Cactus")]  // the download site, not the creator
    public void FileName_WithoutAPlausibleName(string fileName) => Assert.Null(CreatorNames.FromFileName(fileName));

    [Theory]
    [InlineData("simsTrouble", "simsTrouble")]
    [InlineData("simsTrouble CC", "simsTrouble")]
    [InlineData("moonlitbuilds stuff", "moonlitbuilds")]
    [InlineData("CC by Peacemaker", "Peacemaker")]
    [InlineData("Simpliciaty_Mods", "Simpliciaty")]
    public void FolderName_NamedAfterACreator(string folder, string creator) =>
        Assert.Equal(creator, CreatorNames.FromFolderName(folder));

    [Theory]
    [InlineData("Aliaska - Slow August", "Aliaska")]                // "Creator - Set"
    [InlineData("Joyce - BREEZE Part1", "Joyce")]
    [InlineData("Charly Pancakes - SLEEPYHEAD", "Charly Pancakes")] // the dash makes a two-word name clear
    [InlineData("LC - Coastal Granddaughter", "LC")]                // short, so the detector keeps it a suggestion
    [InlineData("VALIA_Cozy_Cabin_Bedroom", "VALIA")]               // "Creator_Set": only the first token counts
    [InlineData("Pierisim_OAK_HOUSE_part2", "Pierisim")]
    [InlineData("sixamcc_living room for cozy family", "sixamcc")]
    [InlineData("Mini pack Home atmosphere by MAX20", "MAX20")]     // a by-line
    public void FolderName_CreatorThenSet(string folder, string creator) =>
        Assert.Equal(creator, CreatorNames.FromFolderName(folder));

    [Theory]
    [InlineData("Bedroom - Set 2")]               // a topic before the dash
    [InlineData("Leaf-Motif Botanic Boudoir")]    // a bare hyphen may be inside a name: not a separator in folders
    [InlineData("Simple Live Kitchen - Part 1")]  // too many words before the dash for a name
    [InlineData("hair_long")]
    public void FolderName_SetWithoutACreator(string folder) => Assert.Null(CreatorNames.FromFolderName(folder));

    [Theory]
    [InlineData("LC - Pool Float", "LC")]
    [InlineData("PC-TS4-Armchair", "PC")]
    [InlineData("[LS] BG Kitchen Jars", "LS")]
    [InlineData("TV Stand", null)]      // a space alone doesn't separate a tag
    [InlineData("YF_Top", null)]        // an age/gender code
    [InlineData("CC_Pack", null)]       // filler
    [InlineData("bs_Sofa", null)]       // only capitals look like initials
    [InlineData("simsTrouble_Bob", null)]
    public void ShortPrefix(string fileName, string? initials) =>
        Assert.Equal(initials, CreatorNames.FromShortPrefix(fileName)?.Name);

    [Theory]
    [InlineData("Hair")]
    [InlineData("CAS")]
    [InlineData("Build Buy")]
    [InlineData("house_filing")]            // a topic word makes it a topic folder
    [InlineData("clothes&hair&accessory")]  // not a name's characters
    [InlineData("New folder")]              // filler only
    [InlineData("New folder (2)")]
    [InlineData("CC")]
    [InlineData("2023")]
    [InlineData("Kiara Zurk")]              // two words: can't tell a name from a phrase
    [InlineData("Mods_Disabled")]
    [InlineData("SEPARATED")]               // how the files were sorted, not who made them
    public void FolderName_NotACreator(string folder) => Assert.Null(CreatorNames.FromFolderName(folder));

    [Fact]
    public void Keys_IgnoreCase() => Assert.Equal(CreatorNames.KeyOf("simsTrouble"), CreatorNames.KeyOf("SIMSTROUBLE"));

    [Theory]
    [InlineData(@"CAS\Hair\simsTrouble_Bob.package", "simsTrouble_Bob")]
    [InlineData("CAS/simsTrouble_Bob.package", "simsTrouble_Bob")]
    [InlineData("Resource.cfg", "Resource")]
    [InlineData(@"C:\Downloads\set.v2.zip", "set.v2")]
    public void FileNameWithoutExtension_EitherSeparator(string path, string expected) =>
        Assert.Equal(expected, CreatorNames.FileNameWithoutExtension(path));
}
