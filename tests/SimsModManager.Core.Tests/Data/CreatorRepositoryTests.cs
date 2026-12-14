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

    [Fact]
    public async Task MoveToUnknown_ReplacesAMove_AndTheDetectorGivesTheFileNoCreator()
    {
        await _creators.AssignFilesAsync(["simsTrouble_top.package"], "Bella", Now);

        var change = await _creators.MoveToUnknownAsync(["SIMSTROUBLE_top.package", "simsTrouble_skirt.package"], Now);

        Assert.Equal("", change.Creator);
        Assert.Equal(new Dictionary<string, string?> { ["SIMSTROUBLE_top.package"] = "Bella", ["simsTrouble_skirt.package"] = null }, change.Previous);
        var set = await _creators.GetRuleSetAsync();
        Assert.Empty(set.Rules);
        Assert.Equal(["SIMSTROUBLE_top.package", "simsTrouble_skirt.package"], set.UnknownFiles);
        var matches = CreatorDetector.Detect([new(@"simsTrouble\simsTrouble_top.package"), new(@"simsTrouble\simsTrouble_dress.package")], set);
        Assert.Null(matches[0]);
        Assert.Equal("simsTrouble", matches[1]?.Name);
    }

    [Fact]
    public async Task MoveToUnknown_IsUndone_AndMovingOrResetting_TakesAFileOffTheList()
    {
        await _creators.AssignFilesAsync(["a.package"], "Bella", Now);
        var toUnknown = await _creators.MoveToUnknownAsync(["a.package", "b.package"], Now);

        await _creators.RestoreFilesAsync(toUnknown, Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Empty(set.UnknownFiles);
        Assert.Equal(("a.package", "Bella"), Assert.Single(set.Rules) is var r ? (r.Pattern, r.Creator) : default);

        await _creators.MoveToUnknownAsync(["a.package", "b.package"], Now);
        var toSundae = await _creators.AssignFilesAsync(["A.package"], "Sundae", Now);
        await _creators.ResetFilesAsync(["b.package"]);

        Assert.Equal(["a.package"], toSundae.WasUnknown);
        Assert.Empty((await _creators.GetRuleSetAsync()).UnknownFiles);

        await _creators.RestoreFilesAsync(toSundae, Now); // undoing the move puts it back on the Unknown list

        Assert.Equal(["a.package"], (await _creators.GetRuleSetAsync()).UnknownFiles);
    }

    [Fact]
    public async Task MoveGroups_WithARule_IsUndoneExactly_AndUnconfirmsANewCreator()
    {
        await _creators.MoveToUnknownAsync(["PC_lamp.package"], Now);

        var result = await _creators.MoveGroupsAsync(
            [new GroupMove("Peachy", ["PC_lamp.package", "PC_rug.package"], CreatorRuleKind.Prefix, "PC_")], Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["Peachy"], set.KnownCreators);
        Assert.Empty(set.UnknownFiles); // the rule can claim the file the user had sent to Unknown
        Assert.Equal("Peachy", CreatorDetector.Detect([new("PC_lamp.package")], set)[0]?.Name);

        await _creators.UndoGroupsAsync(result, Now);

        set = await _creators.GetRuleSetAsync();
        Assert.Empty(set.Rules);
        Assert.Empty(set.KnownCreators); // it was only a suggestion before
        Assert.Equal(["PC_lamp.package"], set.UnknownFiles);
    }

    [Fact]
    public async Task UndoingAGroupMove_KeepsARuleThatWasAlreadyThere_AndAConfirmedCreator()
    {
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "PC_", "Peachy", Now);

        var result = await _creators.MoveGroupsAsync([new GroupMove("Peachy", ["PC_lamp.package"], CreatorRuleKind.Prefix, "PC_")], Now);
        Assert.Empty(result.AddedRuleIds);
        await _creators.UndoGroupsAsync(result, Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(("PC_", "Peachy"), Assert.Single(set.Rules) is var r ? (r.Pattern, r.Creator) : default);
        Assert.Equal(["Peachy"], set.KnownCreators);
    }

    [Fact]
    public async Task MoveGroups_WithoutARule_AssignsEachFile_AndUndoRestoresThemAndTheNotCreatorList()
    {
        await _creators.AssignFilesAsync(["desk.package"], "Bella", Now);
        await _creators.IgnoreAsync("iStudy", Now);

        var result = await _creators.MoveGroupsAsync(
            [new GroupMove("iStudy", ["desk.package", "book.package"]), new GroupMove("Sundae", ["cake.package"])], Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Equal(["Bella", "iStudy", "Sundae"], set.KnownCreators.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Empty(set.NotCreators);
        Assert.Equal("iStudy", CreatorDetector.Detect([new("desk.package")], set)[0]?.Name);

        await _creators.UndoGroupsAsync(result, Now);

        set = await _creators.GetRuleSetAsync();
        Assert.Equal(("desk.package", "Bella"), Assert.Single(set.Rules) is var r ? (r.Pattern, r.Creator) : default);
        Assert.Equal(["Bella"], set.KnownCreators);
        Assert.Equal(["iStudy"], set.NotCreators);
    }

    [Fact]
    public async Task UndoingGroupMoves_WhenTwoGroupsShareAFileName_PutsThatFileBackWhereItWas()
    {
        // The same file name in two folders lands in two groups; the second move records the first as "previous".
        var result = await _creators.MoveGroupsAsync(
            [new GroupMove("Bella", ["same.package", "a.package"]), new GroupMove("Sundae", ["same.package", "b.package"])], Now);

        await _creators.UndoGroupsAsync(result, Now);

        var set = await _creators.GetRuleSetAsync();
        Assert.Empty(set.Rules);
        Assert.Empty(set.KnownCreators);
    }

    [Fact]
    public async Task AFileSentToUnknown_BeatsTheUsersOwnPrefixAndFolderRules()
    {
        await _creators.AddRuleAsync(CreatorRuleKind.Prefix, "PC_", "Peachy", Now);
        await _creators.AddRuleAsync(CreatorRuleKind.Folder, "Peachy", "Peachy", Now);
        await _creators.MoveToUnknownAsync(["PC_lamp.package"], Now);

        var matches = CreatorDetector.Detect([new(@"Peachy\PC_lamp.package"), new(@"Peachy\PC_rug.package")], await _creators.GetRuleSetAsync());

        Assert.Null(matches[0]);
        Assert.Equal("Peachy", matches[1]?.Name);
    }
}
