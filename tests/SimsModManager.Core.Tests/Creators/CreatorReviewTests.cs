using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Files;

namespace SimsModManager.Core.Tests.Creators;

public sealed class CreatorReviewTests
{
    private static readonly FileClassification Hair = new(Category.CreateASim, CasSubcategory.Hair, ClassificationHints.None);
    private static readonly FileClassification Decor = new(Category.BuildBuy, null, ClassificationHints.None);

    private static (IReadOnlyList<ReviewFile> Files, CreatorReviewResult Review) Review(
        IReadOnlyList<(string Path, ZoneInfo? Zone, FileClassification Kind)> files, params string[] confirmed)
    {
        var rules = new CreatorRuleSet([], confirmed);
        var matches = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(f.Path, f.Zone))], rules);
        var review = files.Select((f, i) => new ReviewFile(f.Path, f.Zone, matches[i], f.Kind)).ToList();
        return (review, CreatorReview.Summarize(review, confirmed));
    }

    private static (string, ZoneInfo?, FileClassification) F(string path, FileClassification? kind = null, string? page = null) =>
        (path, page is null ? null : new ZoneInfo(null, page), kind ?? Hair);

    [Fact]
    public void OneRowPerCreator_WithSitesBasisAndSamples()
    {
        var (_, review) = Review(
        [
            F("simsTrouble_WavyBob_Hair.package", page: "https://www.patreon.com/simstrouble"),
            F("simsTrouble_CargoPants_F.package", page: "https://www.patreon.com/simstrouble"),
            F("simsTrouble_Top.package"),
            F("[Peacemaker] Long Bob.package"),
        ]);

        var top = review.Creators[0];
        Assert.Equal(("simstrouble", 3), (top.Name, top.Files.Count)); // spelled as most files' strongest clue spells it
        Assert.Equal(["Patreon"], top.Sites);
        Assert.Equal("prefix simsTrouble_", top.Basis);
        Assert.Equal(new CreatorSample("", "simsTrouble_", "CargoPants_F.package"), top.Samples[0]);
        Assert.Equal(2, top.Samples.Count);
        Assert.False(top.IsConfirmed);
        Assert.Equal("Peacemaker", review.Creators[1].Name);
        Assert.Equal(0, review.UnknownFiles);
    }

    [Fact]
    public void ConfirmedCreators_AreMarked_AndDontNeedReview()
    {
        var (_, review) = Review([F("simsTrouble_Bob.package"), F("Peacemaker_Sofa.package")], "simstrouble");

        var confirmed = review.Creators.Single(c => c.IsConfirmed);
        Assert.Equal("simstrouble", confirmed.Name); // the confirmed spelling wins
        Assert.False(confirmed.NeedsReview);
        Assert.True(review.Creators.Single(c => !c.IsConfirmed).NeedsReview); // 60% < 85%
    }

    [Fact]
    public void SameLettersDifferentSpacing_IsAPossibleDuplicate()
    {
        var (_, review) = Review(
        [
            F("[Velvet CC] Satin Gown.package"), F("[Velvet CC] Heels.package"), F("[Velvet CC] Choker.package"),
            F("velvetcc-earrings-pearl.package"),
        ]);

        var small = review.Creators.Single(c => c.Name == "velvetcc");
        Assert.Equal("Velvet CC", small.PossibleDuplicateOf);
        Assert.True(small.NeedsReview);
        Assert.Null(review.Creators.Single(c => c.Name == "Velvet CC").PossibleDuplicateOf);
    }

    [Fact]
    public void UnknownFiles_ClusterByShortPrefix_WithARuleToClaimThem()
    {
        var (files, review) = Review(
        [
            F("PC-TS4-LD-Armchair.package", Decor), F("PC-TS4-LD-Pendant.package", Decor), F("pc-TS4-Lamp.package", Decor),
            F("LC - Butcher Block.package", Decor), F("LC - Frame.package", Decor), F("LC - Rug.package", Decor),
            F("[ab] Vase.package", Decor), F("[ab] Bowl.package", Decor), F("[AB] Plate.package", Decor),
            F("untitled(3).package"), F("new hair final FINAL.package"),
        ]);

        Assert.Equal(11, review.UnknownFiles);
        Assert.Equal(["PC-*", "LC -*", "[ab] *"], review.Clusters.Select(c => c.Label));
        Assert.All(review.Clusters, c => Assert.Equal((CreatorRuleKind?)CreatorRuleKind.Prefix, c.RuleKind));
        Assert.Equal("LC -", review.Clusters[1].RulePattern);
        Assert.Equal([Decor], review.Clusters[0].Kinds);
        Assert.Equal(["new hair final FINAL.package", "untitled(3).package"], review.LooseFiles.Select(i => files[i].RelativePath));
    }

    [Fact]
    public void UnknownFiles_WithTheSameSuggestion_Cluster_WithIt()
    {
        var (_, review) = Review(
        [
            F(@"iStudy\CreativeBook.package", Decor), F(@"iStudy\LeatherNotebook.package", Decor), F(@"iStudy\Desk.package", Decor),
        ]);

        var cluster = Assert.Single(review.Clusters);
        Assert.Equal("folder “iStudy”", cluster.Label);
        Assert.Equal((CreatorRuleKind.Folder, "iStudy"), (cluster.RuleKind, cluster.RulePattern));
        Assert.Equal(("iStudy", 45, CreatorSignal.Folder), (cluster.Suggestion, cluster.SuggestionPercent, cluster.SuggestionSignal));
        Assert.Empty(review.LooseFiles);
    }

    [Fact]
    public void ConfirmingASuggestion_MakesItsFilesConfident()
    {
        var files = new[] { F(@"iStudy\CreativeBook.package", Decor), F(@"iStudy\Desk.package", Decor) };

        var (_, review) = Review(files, "iStudy");

        Assert.Equal(("iStudy", 2), (review.Creators.Single().Name, review.Creators.Single().Files.Count));
        Assert.Equal(0, review.UnknownFiles);
    }

    [Fact]
    public void FolderEvidence_ShowsAsAFolderSource()
    {
        var (_, review) = Review([F(@"moonlitbuilds\moonlitbuilds_kitchen.package", page: "https://www.patreon.com/posts/kitchen-1")]);

        Assert.Equal(["Patreon", CreatorReview.FolderSite], review.Creators[0].Sites);
    }
}
