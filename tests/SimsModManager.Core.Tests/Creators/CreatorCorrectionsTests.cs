using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;

namespace SimsModManager.Core.Tests.Creators;

/// <summary>The review's "Not a creator" and "Move to…": what they do to detection.</summary>
public sealed class CreatorCorrectionsTests
{
    private static IReadOnlyList<CreatorMatch?> Detect(CreatorRuleSet rules, params string[] paths) =>
        CreatorDetector.Detect([.. paths.Select(p => new CreatorInput(p))], rules);

    private static CreatorRuleSet NotCreators(params string[] names) => CreatorRuleSet.Empty with { NotCreators = names };

    [Fact]
    public void NotACreator_IsNeverDetected()
    {
        string[] files = ["Knitwear_cropped.package", "Knitwear_oversized_tee.package", "Knitwear_tank.package"];
        Assert.All(Detect(CreatorRuleSet.Empty, files), m => Assert.Equal("Knitwear", m?.Name));

        var after = Detect(NotCreators("knitwear"), files);

        Assert.All(after, Assert.Null);
    }

    [Fact]
    public void NotACreator_FallsBackToTheNextClue()
    {
        var match = Detect(NotCreators("Hair"), @"simsTrouble\Hair\Hair_messy_bun.package")[0];

        Assert.Equal("simsTrouble", match?.Name); // the folder above "Hair"
        Assert.DoesNotContain(match?.Evidence ?? [], e => e.Detail.Contains("Hair", StringComparison.Ordinal));
    }

    [Fact]
    public void NotACreator_StaysOut_WhenAnotherClueNamesIt()
    {
        var zone = new Files.ZoneInfo(null, "https://www.patreon.com/simstrouble");
        var match = CreatorDetector.Detect([new CreatorInput("WavyBob.package", zone)], NotCreators("simstrouble"))[0];

        Assert.Null(match);
    }

    [Fact]
    public void NotACreator_ThroughAnAlias_IsIgnoredToo()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Alias, "toppy", "Top")], []) { NotCreators = ["Top"] };

        Assert.All(Detect(rules, "toppy_a.package", "toppy_b.package"), Assert.Null);
    }

    [Fact]
    public void AUserRule_StillWins_OverANotCreatorName()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.Prefix, "Top_", "Top")], []) { NotCreators = ["Top"] };

        Assert.Equal("Top", Detect(rules, "Top_tank.package")[0]?.Name);
    }

    [Fact]
    public void AMovedFile_GoesToItsCreator_BeforeEveryOtherRule()
    {
        var rules = new CreatorRuleSet(
            [
                new CreatorRule(CreatorRuleKind.Prefix, "PP_", "PixelPeach", Priority: 10),
                new CreatorRule(CreatorRuleKind.FileName, "pp_x_bella_lace_dress.package", "Bella"),
            ],
            ["PixelPeach", "Bella"]);

        var matches = Detect(rules, @"PixelPeach\Collab\PP_x_bella_lace_dress.package", @"Organized\PP_x_Bella_Lace_Dress.package", "PP_ribbon.package");

        Assert.Equal(new CreatorEvidence(CreatorSignal.Assigned, "set by you"), Assert.Single(matches[0]?.Evidence ?? []));
        Assert.Equal(("Bella", 100), (matches[0]?.Name, matches[0]?.Percent));
        Assert.Equal("Bella", matches[1]?.Name); // by name, wherever it is, ignoring case
        Assert.Equal("PixelPeach", matches[2]?.Name);
    }

    [Fact]
    public void AMovedFile_FollowsAMerge()
    {
        var rules = new CreatorRuleSet(
            [new CreatorRule(CreatorRuleKind.FileName, "a.package", "bella"), new CreatorRule(CreatorRuleKind.Alias, "bella", "BellaRose Sims")],
            ["BellaRose Sims"]);

        Assert.Equal("BellaRose Sims", Detect(rules, "a.package")[0]?.Name);
    }

    [Fact]
    public void Review_NamesTheBasis_OfMovedFiles()
    {
        var rules = new CreatorRuleSet([new CreatorRule(CreatorRuleKind.FileName, "untitled(3).package", "Bella")], ["Bella"]);
        var files = new[] { "untitled(3).package" };
        var matches = Detect(rules, files);

        var review = CreatorReview.Summarize([new ReviewFile(files[0], null, matches[0], new FileClassification(Category.CreateASim, CasSubcategory.Shoes, ClassificationHints.None))], rules.KnownCreators);

        var row = Assert.Single(review.Creators);
        Assert.Equal((CreatorSignal.Assigned, "files you moved here", true), (row.BasisSignal, row.Basis, row.IsConfirmed));
    }
}
