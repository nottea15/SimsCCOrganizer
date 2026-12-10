using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

public sealed class CreatorRepositoryTests : IAsyncLifetime, IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private readonly TempDirectory _temp = new();
    private readonly Database _db;
    private readonly CreatorRepository _creators;

    public CreatorRepositoryTests()
    {
        _db = new Database(_temp.Combine("index.db"));
        _creators = new CreatorRepository(_db);
    }

    public Task InitializeAsync() => _db.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Confirm_IsIdempotent_AndKeepsTheFirstSpelling()
    {
        await _creators.ConfirmAsync(["simsTrouble", "PixelPeach"], Now);
        await _creators.ConfirmAsync(["SIMSTROUBLE"], Now);

        var set = await _creators.GetRuleSetAsync();

        Assert.Equal(["simsTrouble", "PixelPeach"], set.KnownCreators);
        Assert.Empty(set.Rules);
    }

    [Fact]
    public async Task Rename_ToANewSpelling_UpdatesIt_WithoutAnAlias()
    {
        await _creators.ConfirmAsync(["simstrouble"], Now);

        await _creators.MergeAsync("simstrouble", "SimsTrouble", Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["SimsTrouble"], set.KnownCreators);
        Assert.Empty(set.Rules);
    }

    [Fact]
    public async Task MergeInto_AddsAnAlias_AndMovesTheOldCreatorsRules()
    {
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "vv_", "velvetcc", Now);

        await _creators.MergeAsync("velvetcc", "Velvet CC", Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["Velvet CC"], set.KnownCreators);
        Assert.Contains(new CreatorRule(CreatorRuleKind.Alias, "velvetcc", "Velvet CC"), set.Rules);
        Assert.Contains(new CreatorRule(CreatorRuleKind.Prefix, "vv_", "Velvet CC"), set.Rules);

        // And the detector follows: files by either name are now Velvet CC's.
        var matches = CreatorDetector.Detect([new("velvetcc-earrings.package"), new("vv_choker.package")], set);
        Assert.All(matches, m => Assert.Equal("Velvet CC", m?.Name));
    }

    [Fact]
    public async Task MergingTheSameNameTwice_KeepsOneAlias_EvenForNonLatinNames()
    {
        await _creators.MergeAsync("Мишка", "Mishka", Now);
        await _creators.MergeAsync("МИШКА", "MishkaCC", Now);

        var set = await _creators.GetRuleSetAsync();
        var alias = Assert.Single(set.Rules, r => r.Kind == CreatorRuleKind.Alias);
        Assert.Equal("MishkaCC", alias.Creator);
    }

    [Fact]
    public async Task Unconfirm_RemovesAPlainConfirmation_ButNotACreatorWithRules()
    {
        await _creators.ConfirmAsync(["PixelPeach"], Now);
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "xyz_", "xyzStudio", Now);

        Assert.True(await _creators.UnconfirmAsync("pixelpeach"));
        Assert.False(await _creators.UnconfirmAsync("xyzStudio"));

        Assert.Equal(["xyzStudio"], (await _creators.GetRuleSetAsync()).KnownCreators);
    }

    [Fact]
    public async Task UnconfirmMany_RemovesPlainConfirmations_AndCountsThem()
    {
        await _creators.ConfirmAsync(["PixelPeach", "Peacemaker"], Now);
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "xyz_", "xyzStudio", Now);

        Assert.Equal(2, await _creators.UnconfirmAsync(["pixelpeach", "Peacemaker", "xyzStudio", "nobody"]));

        Assert.Equal(["xyzStudio"], (await _creators.GetRuleSetAsync()).KnownCreators);
    }

    [Fact]
    public async Task Rules_NewestFirst()
    {
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "pp", "Pinkpanda", Now);
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "pp_", "PixelPeach", Now);

        var set = await _creators.GetRuleSetAsync();

        Assert.Equal(["pp_", "pp"], set.Rules.Select(r => r.Pattern));
        Assert.Equal("PixelPeach", CreatorDetector.Detect([new("pp_ribbon.package")], set)[0]?.Name);
    }

    [Theory]
    [InlineData("", "x")]
    [InlineData("x", " ")]
    public async Task BlankNames_AreRefused(string from, string into)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _creators.MergeAsync(from, into, Now));
        await Assert.ThrowsAsync<ArgumentException>(() => _creators.AddRuleAsync(CreatorRuleKind.Prefix, from, into, Now));
    }

    [Fact]
    public async Task Ignore_ListsTheName_OnceAndRestoreTakesItBack()
    {
        Assert.True(await _creators.IgnoreAsync("Hair", Now));
        Assert.False(await _creators.IgnoreAsync("HAIR", Now));
        Assert.True(await _creators.IgnoreAsync("Top", Now));

        Assert.Equal(["Hair", "Top"], (await _creators.GetRuleSetAsync()).NotCreators);

        await _creators.RestoreAsync("hair");
        Assert.Equal(["Top"], (await _creators.GetRuleSetAsync()).NotCreators);
    }

    [Fact]
    public async Task Ignore_LeavesAConfirmedCreatorAlone()
    {
        await _creators.ConfirmAsync(["PixelPeach"], Now);

        Assert.False(await _creators.IgnoreAsync("pixelpeach", Now));
        Assert.Empty((await _creators.GetRuleSetAsync()).NotCreators);
    }

    [Fact]
    public async Task ConfirmingOrARule_TakesANameOffTheIgnoredList()
    {
        await _creators.IgnoreAsync("Top", Now);
        await _creators.IgnoreAsync("Hair", Now);

        await _creators.ConfirmAsync(["top"], Now);
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "hr_", "Hair", Now);

        Assert.Empty((await _creators.GetRuleSetAsync()).NotCreators);
    }

    [Fact]
    public async Task AssignFiles_CreatesTheCreator_AndMovesAFileOnlyOnce()
    {
        var first = await _creators.AssignFilesAsync(["a.package", "b.package", "A.PACKAGE"], "Bella", Now);
        var second = await _creators.AssignFilesAsync(["b.package"], "BellaRose Sims", Now);

        Assert.Equal(new Dictionary<string, string?> { ["a.package"] = null, ["b.package"] = null }, first.Previous);
        Assert.Equal(new Dictionary<string, string?> { ["b.package"] = "Bella" }, second.Previous);
        Assert.True(first.CreatedCreator);
        Assert.False(first.WasIgnored);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["Bella", "BellaRose Sims"], set.KnownCreators);
        Assert.Equal([("a.package", "Bella"), ("b.package", "BellaRose Sims")],
            set.Rules.Where(r => r.Kind == CreatorRuleKind.FileName).Select(r => (r.Pattern, r.Creator)).OrderBy(p => p.Pattern));
    }

    [Fact]
    public async Task RestoreFiles_UndoesAMove()
    {
        await _creators.AssignFilesAsync(["b.package"], "Bella", Now);
        var previous = await _creators.AssignFilesAsync(["a.package", "b.package"], "Sundae", Now);

        await _creators.RestoreFilesAsync(previous, Now);

        var rules = (await _creators.GetRuleSetAsync()).Rules;
        Assert.Equal(("b.package", "Bella"), Assert.Single(rules, r => r.Kind == CreatorRuleKind.FileName) is var r ? (r.Pattern, r.Creator) : default);
    }

    [Fact]
    public async Task RestoreFiles_RemovesACreatorTheMoveCreated_AndReIgnoresAName()
    {
        await _creators.ConfirmAsync(["Sundae"], Now);
        await _creators.IgnoreAsync("Bella", Now);
        var toNew = await _creators.AssignFilesAsync(["a.package"], "Bella", Now);
        var toExisting = await _creators.AssignFilesAsync(["b.package"], "Sundae", Now);

        Assert.True(toNew is { CreatedCreator: true, WasIgnored: true });
        Assert.False(toExisting.CreatedCreator);

        await _creators.RestoreFilesAsync(toExisting, Now);
        await _creators.RestoreFilesAsync(toNew, Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["Sundae"], set.KnownCreators); // confirmed before the move, so it stays
        Assert.Equal(["Bella"], set.NotCreators);
        Assert.Empty(set.Rules);
    }

    [Fact]
    public async Task RestoreFiles_KeepsACreatorOtherFilesStillPointAt()
    {
        var first = await _creators.AssignFilesAsync(["a.package"], "Bella", Now);
        await _creators.AssignFilesAsync(["b.package"], "Bella", Now);

        await _creators.RestoreFilesAsync(first, Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["Bella"], set.KnownCreators);
        Assert.Equal("b.package", Assert.Single(set.Rules).Pattern);
    }

    [Fact]
    public async Task ResetFiles_HandsThemBackToTheDetector()
    {
        await _creators.AssignFilesAsync(["a.package", "b.package"], "Bella", Now);

        await _creators.ResetFilesAsync(["A.package"]);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal("b.package", Assert.Single(set.Rules).Pattern);
        Assert.Null(CreatorDetector.Detect([new("a.package")], set)[0]);
        Assert.Equal("Bella", CreatorDetector.Detect([new(@"x\b.package")], set)[0]?.Name);
    }

    [Fact]
    public async Task MergingACreator_TakesItsMovedFilesAlong()
    {
        await _creators.AssignFilesAsync(["a.package"], "Bella", Now);

        await _creators.MergeAsync("Bella", "BellaRose Sims", Now);

        Assert.Equal("BellaRose Sims", CreatorDetector.Detect([new("a.package")], await _creators.GetRuleSetAsync())[0]?.Name);
    }
}
