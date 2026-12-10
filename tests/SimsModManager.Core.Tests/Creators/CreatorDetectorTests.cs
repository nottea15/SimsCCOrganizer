using SimsModManager.Core.Creators;
using SimsModManager.Core.Files;

namespace SimsModManager.Core.Tests.Creators;

public sealed class CreatorDetectorTests
{
    private static CreatorMatch? One(string path, ZoneInfo? zone = null, CreatorRuleSet? rules = null) =>
        CreatorDetector.Detect([new CreatorInput(path, zone)], rules)[0];

    private static IReadOnlyList<CreatorMatch?> Many(params string[] paths) =>
        CreatorDetector.Detect([.. paths.Select(p => new CreatorInput(p))]);

    private static ZoneInfo Page(string url) => new(null, url);

    private static ZoneInfo Zip(string path) => new(null, path);

    [Theory]
    [InlineData(@"CAS\simsTrouble_WavyBob_Hair.package", "simsTrouble", 60, CreatorSignal.FileNamePrefix)]
    [InlineData(@"[Peacemaker] Long Bob.package", "Peacemaker", 75, CreatorSignal.BracketTag)]
    [InlineData(@"Simpliciaty-Hair-Oleander.package", "Simpliciaty", 60, CreatorSignal.FileNamePrefix)]
    public void AFileName_Alone(string path, string creator, int percent, CreatorSignal signal)
    {
        var match = One(path);

        Assert.Equal((creator, percent, true), (match?.Name, match?.Percent, match?.IsConfident));
        Assert.Equal(signal, Assert.Single(match?.Evidence ?? []).Signal);
    }

    [Theory]
    [InlineData(@"CAS\Hair\WavyBob.package")]
    [InlineData(@"house_filing\Kitchen Counter 01.package")]
    [InlineData(@"clothes&hair&accessory\Basicsuitset02JACKET.package")]
    [InlineData("Resource.cfg")]
    public void NoClue_NoCreator(string path) => Assert.Null(One(path));

    [Fact]
    public void TheDownloadPage_NamesTheCreator()
    {
        var match = One("WavyBob.package", Page("https://www.patreon.com/simstrouble"));

        Assert.Equal(("simstrouble", 85), (match?.Name, match?.Percent));
        Assert.Equal(new CreatorEvidence(CreatorSignal.SourceUrl, "patreon.com/simstrouble"), Assert.Single(match?.Evidence ?? []));
    }

    [Fact]
    public void AgreeingClues_AddUp_AndKeepTheirEvidence()
    {
        var match = One(@"simsTrouble\simsTrouble_WavyBob.package", Page("https://www.patreon.com/simstrouble"));

        // 1 − (1 − 0.85)(1 − 0.6)(1 − 0.45) = 0.967
        Assert.Equal(97, match?.Percent);
        Assert.Equal([CreatorSignal.SourceUrl, CreatorSignal.FileNamePrefix, CreatorSignal.Folder], match?.Evidence.Select(e => e.Signal));
        Assert.Equal("simstrouble", match?.Name); // spelled as the strongest clue spells it
    }

    [Fact]
    public void CompetingClues_TheStrongerWins()
    {
        var match = One(@"simsTrouble\Peacemaker_Bob.package", Page("https://greenwillowcc.tumblr.com/post/1"));

        Assert.Equal("greenwillowcc", match?.Name);
        Assert.Equal(85, match?.Percent);
    }

    [Fact]
    public void AFolderAlone_IsOnlyASuggestion()
    {
        var match = One(@"CC\moonlitbuilds stuff\kitchen counter.package");

        Assert.Equal("moonlitbuilds", match?.Name);
        Assert.False(match?.IsConfident);
        Assert.Equal(45, match?.Percent);
    }

    [Fact]
    public void AFolderAndAPrefix_Agree()
    {
        var match = One(@"CAS\Hair\simsTrouble\simsTrouble_Bob.package");

        Assert.Equal(78, match?.Percent); // 1 − 0.4 × 0.55
    }

    [Fact]
    public void ANameSharedByManyFiles_IsMoreLikelyACreator()
    {
        var matches = Many("PixelPeach_Ribbon.package", "pixelpeach_Bow.package", "PIXELPEACH_Tie.package", "Lonely_Sofa.package");

        Assert.All(matches.Take(3), m => Assert.Equal(72, m?.Percent)); // 1 − 0.4 × 0.7
        Assert.Contains(new CreatorEvidence(CreatorSignal.SharedName, "3 files"), matches[0]?.Evidence ?? []);
        Assert.Equal(60, matches[3]?.Percent);
    }

    [Fact]
    public void ItemNumbersGluedToTheName_AreOneCreator()
    {
        var matches = Many(
            "ShakeProductions947-HighHeelBoots.package", "ShakeProductions969-HighHeelBoots.package",
            "ShakeProductions992-HighHeels.package", "ShakeProductionsS072302-LeatherBoots(Female).package");

        Assert.All(matches, m => Assert.Equal(("ShakeProductions", 72), (m?.Name, m?.Percent))); // shared by 4 files
        Assert.Contains(new CreatorEvidence(CreatorSignal.FileNamePrefix, "ShakeProductions969-"), matches[1]?.Evidence ?? []);
    }

    [Fact]
    public void CategoryWordsGluedToTheName_AreOneCreator()
    {
        var matches = Many("GCSAcc_HeadbandBunnyEars.package", "GCSHat_HorrorNurseCostume.package", "GCSOutfit_BunnyCostume.package");

        Assert.All(matches, m => Assert.Equal("GCS", m?.Name));
    }

    [Fact]
    public void ANameWithDigits_StaysWhole_WhenNoOtherVariantShares_ItsStem()
    {
        var matches = Many("bbygyal123_sunglasses.package", "bbygyal123_rings.package", "Darte77_Bottom995HQ.package", "Winner9 - Asuna - Bathtub.package");

        Assert.Equal(["bbygyal123", "bbygyal123", "Darte77", "Winner9"], matches.Select(m => m?.Name));
    }

    [Fact]
    public void ASharedName_IsFoundAtTheStartOfFilesWithoutASeparator()
    {
        var matches = Many(
            "ShakeProductions947-HighHeelBoots.package", "ShakeProductions969-HighHeelBoots.package",
            "ShakeProductionsS102304-HighHeelBoots.package",
            "ShakeProductions598.package", "ShakeProductionsVictorianGothic5.package", "ShakeProductionsmith.package");

        Assert.Equal(("ShakeProductions", 60), (matches[3]?.Name, matches[3]?.Percent));
        Assert.Equal("ShakeProductions", matches[4]?.Name);
        Assert.Null(matches[5]); // the name runs on into a lower-case word: a different name
    }

    [Fact]
    public void ACreatorSetFolder_AgreesWithThePrefix()
    {
        var match = One(@"house_filing\Aliaska - Slow August\Aliaska-SlowAugust-ClutteredChair.package");

        Assert.Equal(("Aliaska", 78), (match?.Name, match?.Percent)); // 1 − 0.4 × 0.55
    }

    [Fact]
    public void ASharedTwoLetterPrefix_IsOnlyASuggestion()
    {
        var matches = Many("LC - Pool Float.package", "LC - Beach Towel.package", "LC - Pet Bowl.package");

        Assert.All(matches, m => Assert.Equal(("LC", 30, false), (m?.Name, m?.Percent, m?.IsConfident)));
    }

    [Fact]
    public void ATwoLetterName_StaysASuggestion_EvenWhenTheFolderAgrees()
    {
        var matches = Many(
            @"LC - Coastal Granddaughter\LC - Candle.package", @"LC - Coastal Granddaughter\LC - Lamp.package",
            @"LC - Coastal Granddaughter\LC - Plate.package");

        Assert.All(matches, m => Assert.Equal(("LC", 45, false), (m?.Name, m?.Percent, m?.IsConfident)));
    }

    [Fact]
    public void AOneOffTwoLetterPrefix_SaysNothing() => Assert.Null(Many("TV - Stand.package", "Lonely_Sofa.package")[0]);

    [Fact]
    public void AConfirmedTwoLetterName_IsTrusted()
    {
        var rules = new CreatorRuleSet([], ["LC"]);
        var matches = CreatorDetector.Detect(
            [new CreatorInput("LC - Pool Float.package"), new CreatorInput("LC - Beach Towel.package"), new CreatorInput("LC - Pet Bowl.package")], rules);

        Assert.All(matches, m => Assert.Equal(("LC", 65, true), (m?.Name, m?.Percent, m?.IsConfident))); // 1 − 0.7 × 0.5
    }

    [Fact]
    public void AByLine_BeatsTheFirstWord()
    {
        var match = One("BNX BXBF Top by BANK42n.package");

        Assert.Equal(("BANK42n", 70), (match?.Name, match?.Percent));
    }

    [Fact]
    public void AGluedName_CountsOnlyWhenShared()
    {
        var matches = Many(
            "simkoosMorningRoutineMug.package", "simkoosBattlestationHeadset.package", "simkoosGlossierBrowGel.package",
            "creativeBook.package");

        Assert.All(matches.Take(3), m => Assert.Equal(("simkoos", 51), (m?.Name, m?.Percent))); // 1 − 0.7 × 0.7
        Assert.Null(matches[3]); // one "creative…" file says nothing
    }
    [Fact]
    public void TheArchiveName_NamesTheCreator_ForFilesWithoutAName()
    {
        var match = One("ribbon ponytail.package", Zip(@"C:\Users\me\Downloads\PixelPeach_Hair_Set.zip"));

        Assert.Equal(("PixelPeach", 45), (match?.Name, match?.Percent));
        Assert.Equal(CreatorSignal.ArchiveName, Assert.Single(match?.Evidence ?? []).Signal);
    }

    [Fact]
    public void FilesOfAZipByOneCreator_VouchForTheRest()
    {
        var zip = Zip(@"C:\Downloads\hairs.zip");
        var matches = CreatorDetector.Detect(
        [
            new("PixelPeach_Ribbon.package", zip),
            new("PixelPeach_Bow.package", zip),
            new("ribbon ponytail.package", zip),
            new(@"PixelPeach\loose bangs.package", zip), // a folder suggestion of the same name adds up
        ]);

        Assert.Equal(45, matches[2]?.Percent);
        Assert.False(matches[2]?.IsConfident); // still only a suggestion on its own
        Assert.Equal(CreatorSignal.SameArchive, Assert.Single(matches[2]?.Evidence ?? []).Signal);
        Assert.True(matches[3]?.IsConfident);  // 1 − 0.55 × 0.55 = 0.70
        Assert.Equal("PixelPeach", matches[3]?.Name);
    }

    [Fact]
    public void AZipOfAWholeModsFolder_DoesNotSpreadAnyCreator()
    {
        // What moving CC between PCs looks like: one zip, many creators.
        var zip = Zip(@"C:\Users\me\Downloads\house_filing.zip");
        string[] names = ["simsTrouble_Bob", "simsTrouble_Top", "Peacemaker_Sofa", "Simpliciaty_Hair", "BEORN_Jeans", "felixandre_Lamp"];
        var inputs = names.Select(n => new CreatorInput(n + ".package", zip)).Append(new CreatorInput("Kitchen Counter 01.package", zip)).ToList();

        var matches = CreatorDetector.Detect(inputs);

        Assert.Null(matches[^1]);
    }

    [Fact]
    public void UserRules_AlwaysWin()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Prefix, "xyz_", "xyzStudio")], []);

        var match = One(@"simsTrouble\xyz_hair01.package", Page("https://www.patreon.com/simstrouble"), rules);

        Assert.Equal(("xyzStudio", 100), (match?.Name, match?.Percent));
        Assert.Equal(new CreatorEvidence(CreatorSignal.UserRule, "file names starting with “xyz_”"), Assert.Single(match?.Evidence ?? []));
    }

    [Theory]
    [InlineData(CreatorRuleKind.Regex, @"^gw-", "gw-plant-pothos-01.package", null)]
    [InlineData(CreatorRuleKind.Folder, "Plants", @"BB\Plants\pothos.package", null)]
    [InlineData(CreatorRuleKind.Domain, "greenwillowcc.tumblr.com", "pothos.package", "https://greenwillowcc.tumblr.com/post/1")]
    [InlineData(CreatorRuleKind.Domain, "tumblr.com", "pothos.package", "https://greenwillowcc.tumblr.com/post/1")]
    public void EachRuleKind_Matches(CreatorRuleKind kind, string pattern, string path, string? page)
    {
        var rules = new CreatorRuleSet([new CreatorRule(kind, pattern, "greenWillowCC")], []);

        Assert.Equal("greenWillowCC", One(path, page is null ? null : Page(page), rules)?.Name);
    }

    [Theory]
    [InlineData(CreatorRuleKind.Domain, "illowcc.tumblr.com", "https://greenwillowcc.tumblr.com/post/1")] // not a whole label
    [InlineData(CreatorRuleKind.Folder, "Plants", null)]  // the file's own name isn't a folder
    [InlineData(CreatorRuleKind.Regex, "([", null)]        // invalid: matches nothing, breaks nothing
    [InlineData(CreatorRuleKind.Prefix, "", null)]
    public void RulesThatDontMatch(CreatorRuleKind kind, string pattern, string? page)
    {
        var rules = new CreatorRuleSet([new CreatorRule(kind, pattern, "Someone")], []);

        Assert.NotEqual("Someone", One("Plants.package", page is null ? null : Page(page), rules)?.Name);
    }

    [Fact]
    public void APathologicalRegex_TimesOut_InsteadOfHanging()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Regex, "^(a+)+$", "Someone")], []);

        Assert.Null(One(new string('a', 40) + "!.package", rules: rules));
    }

    [Fact]
    public void HigherPriorityRules_WinOverEarlierOnes()
    {
        var rules = new CreatorRuleSet(
        [
            new CreatorRule(CreatorRuleKind.Prefix, "pp", "Pinkpanda"),
            new CreatorRule(CreatorRuleKind.Prefix, "pp_", "PixelPeach", Priority: 1),
        ], []);

        Assert.Equal("PixelPeach", One("pp_hairphysics.ts4script", rules: rules)?.Name);
        Assert.Equal("Pinkpanda", One("ppsofa.package", rules: rules)?.Name);
    }

    [Fact]
    public void Aliases_MergeNames_AndTheirClues()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Alias, "velvetcc", "Velvet CC")], []);

        var match = CreatorDetector.Detect([new CreatorInput(@"Velvet\velvetcc-earrings-pearl.package")], rules)[0];

        Assert.Equal("Velvet CC", match?.Name);
        Assert.Equal(60, match?.Percent);
    }

    [Fact]
    public void ConfirmedCreators_AreRecognised_EvenWithoutASeparator()
    {
        var rules = new CreatorRuleSet([], ["SimsTrouble"]);

        var glued = One("simstroubleWavyBob.package", rules: rules);
        var prefixed = One("simstrouble_Top.package", rules: rules);
        var folder = One(@"CAS\SimsTrouble\WavyBob.package", rules: rules);

        Assert.Equal(("SimsTrouble", 70), (glued?.Name, glued?.Percent));
        Assert.Equal(("SimsTrouble", 80), (prefixed?.Name, prefixed?.Percent)); // the confirmed spelling, 1 − 0.4 × 0.5
        Assert.True(folder?.IsConfident);   // an organized folder of a confirmed creator: 1 − 0.55 × 0.5 = 0.725
    }

    [Fact]
    public void ShortConfirmedNames_AreNotFoundInsideWords()
    {
        var rules = new CreatorRuleSet([], ["Ali"]);

        Assert.Null(One("Alicehair.package", rules: rules));
    }

    [Fact]
    public void Detection_NeverReaches100_WithoutARule()
    {
        // URL 0.85, bracket 0.75, folder 0.45, archive name 0.45, confirmed 0.5: 0.9943 before the cap.
        var zone = new ZoneInfo(@"C:\Downloads\simsTrouble.zip", "https://www.patreon.com/simstrouble");
        var match = One(@"simsTrouble\[simsTrouble] Bob.package", zone, new CreatorRuleSet([], ["simsTrouble"]));

        Assert.Equal(CreatorDetector.MaxDetected, match?.Confidence);
    }

    [Fact]
    public void ALargeLibrary_IsDetectedQuickly()
    {
        var inputs = Enumerable.Range(0, 100_000)
            .Select(i => new CreatorInput($@"CC\Creator{i % 500}\Creator{i % 500}_Item{i}.package", Zip($@"C:\Downloads\set{i % 50}.zip")))
            .ToList();
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Regex, "^Creator1_", "One")], [.. Enumerable.Range(0, 150).Select(i => $"Known{i}Name")]);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var matches = CreatorDetector.Detect(inputs, rules);

        Assert.All(matches, m => Assert.True(m?.IsConfident));
        // Typically well under a second; the bound only catches an accidental O(n²), not a busy machine.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
    }
}
