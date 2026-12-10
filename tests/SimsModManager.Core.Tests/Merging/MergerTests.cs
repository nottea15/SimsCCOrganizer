using LlamaLogic.Packages;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Merging;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;
using SimsModManager.Core.Tests.Operations;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Merging;

/// <summary>Merge and unmerge on a scanned sandbox, through the real journal. Phase 8's "done when" is the first test.</summary>
public sealed class MergerTests : IDisposable
{
    private const string Target = @"Mods\CC\cc_merged.package";
    private readonly JournalFixture _f = new();

    public void Dispose() => _f.Dispose();

    private Merger NewMerger(OperationJournal? journal = null) => new(journal ?? _f.Journal, new MergeRepository(_f.Database), new LibraryIndexer(_f.Libraries, _f.Files), TimeProvider.System);

    private Unmerger NewUnmerger(OperationJournal? journal = null) => new(journal ?? _f.Journal, new LibraryIndexer(_f.Libraries, _f.Files));

    private async Task<IReadOnlyList<ActiveMerge>> ActiveAsync() =>
        ActiveMerge.Find(await new MergeRepository(_f.Database).ListAsync(_f.Library.Id), await _f.Files.ListAsync(_f.Library.Id));

    private async Task<MergeCheck> CheckAllAsync(CollisionPolicy policy = CollisionPolicy.LeaveOut) =>
        await MergeChecker.CheckAsync(_f.Paths, await _f.Files.ListAsync(_f.Library.Id), policy);

    [Fact]
    public async Task Merge_ThenUnmerge_GivesBackTheOriginals_HashIdentical()
    {
        await _f.BuildAsync();
        await SaveZLibPackageAsync(_f.Mods(@"CC\Hair\zipped.package"));
        await _f.RescanAsync();
        var originals = new Dictionary<string, string>();
        foreach (var file in Directory.EnumerateFiles(_f.Paths.Mods, "*.package", SearchOption.AllDirectories))
        {
            originals[file] = await ContentHasher.HashFileAsync(file);
        }

        var resources = await ReadAllAsync(originals.Keys);
        var check = await CheckAllAsync();
        Assert.Equal(5, check.Included.Count);
        Assert.Empty(check.Excluded);

        var result = await NewMerger().MergeAsync(_f.Library, new MergeRequest(check, Target));

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.All(originals.Keys, path => Assert.False(File.Exists(path)));
        var mergedPath = Path.Combine(_f.Paths.Root, Target);
        Assert.Equal(resources, await ReadAllAsync([mergedPath])); // every resource, byte for byte once decompressed
        var active = Assert.Single(await ActiveAsync());
        Assert.False(active.Changed);
        Assert.Equal(5, active.Record.Files.Count);
        Assert.Equal(@"CC\cc_merged.package", active.File.RelativePath);
        var folder = Path.Combine(_f.Journal.MergeRoot, active.Record.Key);
        Assert.True(File.Exists(Path.Combine(folder, MergeManifest.ArchiveName)));
        Assert.True(File.Exists(Path.Combine(folder, MergeManifest.FileName)));
        Assert.False(File.Exists(Path.Combine(folder, Merger.StagedPackageName)), "the merged file moved into Mods");

        var unmerged = await NewUnmerger().UnmergeAsync(_f.Library, active);

        Assert.Equal(OperationStatus.Done, unmerged.Status);
        foreach (var (path, hash) in originals)
        {
            Assert.Equal(hash, await ContentHasher.HashFileAsync(path));
        }

        Assert.False(File.Exists(mergedPath));
        Assert.Empty(await ActiveAsync());
        Assert.Equal(5, (await _f.Files.ListAsync(_f.Library.Id)).Count);
    }

    [Fact]
    public async Task UndoOfTheMerge_PutsEverythingBack_AndTheMergeDropsOut()
    {
        await _f.BuildAsync();
        var bob = await ContentHasher.HashFileAsync(_f.Mods(@"CC\Hair\bob.package"));
        var result = await NewMerger().MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target));

        await _f.Journal.UndoAsync(_f.Library, result.OperationId);
        await _f.RescanAsync();

        Assert.Equal(bob, await ContentHasher.HashFileAsync(_f.Mods(@"CC\Hair\bob.package")));
        Assert.False(File.Exists(Path.Combine(_f.Paths.Root, Target)));
        Assert.Empty(await ActiveAsync());
    }

    [Fact]
    public async Task UndoOfTheUnmerge_MakesTheMergeWholeAgain()
    {
        await _f.BuildAsync();
        await NewMerger().MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target));
        var unmerged = await NewUnmerger().UnmergeAsync(_f.Library, Assert.Single(await ActiveAsync()));

        await _f.Journal.UndoAsync(_f.Library, unmerged.OperationId);
        await _f.RescanAsync();

        Assert.True(File.Exists(Path.Combine(_f.Paths.Root, Target)));
        Assert.False(File.Exists(_f.Mods("lamp.package")));
        var again = Assert.Single(await ActiveAsync());

        // And it can be taken apart a second time (into a new restore folder: the undo's files there are left alone).
        Assert.Equal(OperationStatus.Done, (await NewUnmerger().UnmergeAsync(_f.Library, again)).Status);
        Assert.True(File.Exists(_f.Mods("lamp.package")));
    }

    [Fact]
    public async Task Check_LeavesOutScripts_Tuning_Disabled_AndPackagesThatShareAResource()
    {
        await _f.BuildAsync();
        ScriptBuilder.Save(_f.Mods("mod.ts4script"), "mod");
        await new PackageBuilder().AddTuning().SaveAsync(_f.Mods("tuning.package"));
        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(shared).SaveAsync(_f.Mods("neon_set01.package"));
        await new PackageBuilder().AddObject(shared).AddClip().SaveAsync(_f.Mods("neon_set02.package"));
        Directory.CreateDirectory(_f.Paths.ModsDisabled);
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Disabled("off.package"));
        await _f.RescanAsync();

        var leaveOut = await CheckAllAsync();

        Assert.Equal(4, leaveOut.Included.Count);
        Assert.Equal(
            [("mod.ts4script", MergeExclusionReason.Script), ("neon_set01.package", MergeExclusionReason.SharesResources),
             ("neon_set02.package", MergeExclusionReason.SharesResources), ("off.package", MergeExclusionReason.Disabled),
             ("tuning.package", MergeExclusionReason.Tuning)],
            leaveOut.Excluded.Select(e => (e.File.RelativePath, e.Reason)).OrderBy(x => x.RelativePath, StringComparer.Ordinal));
        Assert.Equal(4, leaveOut.Collisions.Count); // definition, catalog, tuning, thumbnail

        var newer = await CheckAllAsync(CollisionPolicy.NewerWins);
        Assert.Equal(6, newer.Included.Count);
        Assert.All(newer.Collisions, c => Assert.Equal("neon_set02.package", c.Winner.RelativePath)); // later name breaks the tie
    }

    [Fact]
    public async Task Check_LeavesOutAFileThatCantBeReadNow_InsteadOfFailing()
    {
        await _f.BuildAsync();
        File.Delete(_f.Mods("lamp.package")); // gone since the scan (a test file in a temp folder)

        var check = await CheckAllAsync();

        Assert.Equal(MergeExclusionReason.CantRead, Assert.Single(check.Excluded).Reason);
        Assert.Equal(3, check.Included.Count);
    }

    [Fact]
    public async Task NewerWins_TakesTheSharedResourceFromTheNewerFile()
    {
        await _f.Database.InitializeAsync();
        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().Add(0x0BADF00D, 0, shared, [1, 1, 1]).AddCasPart(bodyType: 2).SaveAsync(_f.Mods("a_new.package"));
        await new PackageBuilder().Add(0x0BADF00D, 0, shared, [2, 2, 2]).AddCasPart(bodyType: 2).SaveAsync(_f.Mods("b_old.package"));
        File.SetLastWriteTimeUtc(_f.Mods("b_old.package"), DateTime.UtcNow.AddDays(-30));
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods("c.package"));
        await _f.RescanAsync();
        var files = await _f.Files.ListAsync(_f.Library.Id);
        var check = await MergeChecker.CheckAsync(_f.Paths, files, CollisionPolicy.NewerWins);

        await NewMerger().MergeAsync(_f.Library, new MergeRequest(check, @"Mods\merged.package"));

        var package = await DataBasePackedFile.FromPathAsync(_f.Mods("merged.package"), forReadOnly: true);
        await using (package)
        {
            var key = new ResourceKey((ResourceType)0x0BADF00D, 0, shared);
            Assert.Equal([1, 1, 1], (await package.GetAsync(key)).ToArray());
        }
    }

    [Fact]
    public async Task Merge_IsRefused_WithoutTouchingMods_AndForgetsItself()
    {
        await _f.BuildAsync();
        var merger = NewMerger();
        var check = await CheckAllAsync();

        await Assert.ThrowsAsync<OperationRefusedException>(() => merger.MergeAsync(_f.Library, new MergeRequest(check, @"Mods\CC\sofa.package")));
        await Assert.ThrowsAsync<OperationRefusedException>(() => merger.MergeAsync(_f.Library, new MergeRequest(check, @"Tray\x.package")));
        await Assert.ThrowsAsync<OperationRefusedException>(() => merger.MergeAsync(_f.Library, new MergeRequest(check, @"Mods\..\x.package")));
        await Assert.ThrowsAsync<OperationRefusedException>(() => merger.MergeAsync(_f.Library, new MergeRequest(check, @"Mods\a\b\c\d\e\f\x.package")));
        await Assert.ThrowsAsync<OperationRefusedException>(() => merger.MergeAsync(_f.Library, new MergeRequest(check with { Included = [check.Included[0]] }, Target)));

        _f.GameRunning = true;
        await Assert.ThrowsAsync<OperationRefusedException>(() => merger.MergeAsync(_f.Library, new MergeRequest(check, Target)));

        Assert.True(File.Exists(_f.Mods("lamp.package")));
        Assert.Empty(await new MergeRepository(_f.Database).ListAsync(_f.Library.Id));
        Assert.True(!Directory.Exists(_f.Journal.MergeRoot) || !Directory.EnumerateDirectories(_f.Journal.MergeRoot).Any(), "a refused merge stages nothing");
    }

    [Fact]
    public async Task Unmerge_IsRefused_WhenTheArchiveDoesntMatch()
    {
        await _f.BuildAsync();
        await NewMerger().MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target));
        var active = Assert.Single(await ActiveAsync());
        var tampered = active with { Record = active.Record with { Files = [.. active.Record.Files.Select(f => f with { ContentHash = "00" })] } };

        var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => NewUnmerger().UnmergeAsync(_f.Library, tampered));

        Assert.Contains("doesn't match", refused.Reasons[0], StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_f.Paths.Root, Target)));
        Assert.False(File.Exists(_f.Mods("lamp.package")));
    }

    [Fact]
    public async Task AnUndoneMerge_IsNoLongerListed()
    {
        await _f.BuildAsync();
        var repository = new MergeRepository(_f.Database);
        var result = await NewMerger().MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target));
        Assert.Equal(result.OperationId, Assert.Single(await repository.ListAsync(_f.Library.Id)).OperationId);

        await _f.Journal.UndoAsync(_f.Library, result.OperationId);

        Assert.Empty(await repository.ListAsync(_f.Library.Id));
    }

    [Fact]
    public async Task AnUnmergedMerge_NeverClaimsANewFileAtItsOldPath()
    {
        await _f.BuildAsync();
        await NewMerger().MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target));
        await NewUnmerger().UnmergeAsync(_f.Library, Assert.Single(await ActiveAsync()));

        // Something else is saved under the same name later (merged again by hand in Sims 4 Studio, say).
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(_f.Paths.Root, Target));
        await _f.RescanAsync();

        Assert.Empty(await ActiveAsync());
    }

    [Fact]
    public async Task CrashMidMerge_ThenResume_GivesALiveMerge_ThatUnmerges()
    {
        await _f.BuildAsync();
        var originals = await HashModsAsync();
        var trashed = 0;
        using var crashing = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Trash && ++trashed == 2)
            {
                throw new SimulatedCrashException();
            }
        });
        var check = await CheckAllAsync();

        await Assert.ThrowsAsync<SimulatedCrashException>(() => NewMerger(crashing).MergeAsync(_f.Library, new MergeRequest(check, Target)));
        Assert.Empty(await new MergeRepository(_f.Database).ListAsync(_f.Library.Id)); // not live while the batch is unfinished

        var interrupted = Assert.Single(await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id));
        Assert.Equal(OperationStatus.Done, (await _f.Journal.ResumeAsync(_f.Library, interrupted.Id)).Status);
        await _f.RescanAsync();

        var active = Assert.Single(await ActiveAsync());
        Assert.Equal(OperationStatus.Done, (await NewUnmerger().UnmergeAsync(_f.Library, active)).Status);
        foreach (var (path, hash) in originals)
        {
            Assert.Equal(hash, await ContentHasher.HashFileAsync(path));
        }
    }

    [Fact]
    public async Task CrashMidMerge_ThenRollBack_LeavesTheOriginals_AndNoMerge()
    {
        await _f.BuildAsync();
        var originals = await HashModsAsync();
        using var crashing = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Trash)
            {
                throw new SimulatedCrashException();
            }
        });

        await Assert.ThrowsAsync<SimulatedCrashException>(async () => await NewMerger(crashing).MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target)));
        var interrupted = Assert.Single(await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id));
        Assert.Equal(OperationStatus.RolledBack, (await _f.Journal.RollBackAsync(_f.Library, interrupted.Id)).Status);
        await _f.RescanAsync();

        foreach (var (path, hash) in originals)
        {
            Assert.Equal(hash, await ContentHasher.HashFileAsync(path));
        }

        Assert.False(File.Exists(Path.Combine(_f.Paths.Root, Target)));
        Assert.Empty(await ActiveAsync());
    }

    [Fact]
    public async Task MergeAndUnmerge_WorkAcrossVolumes()
    {
        await _f.BuildAsync();
        var originals = await HashModsAsync();
        using var copying = _f.NewJournal(sameVolume: false);

        Assert.Equal(OperationStatus.Done, (await NewMerger(copying).MergeAsync(_f.Library, new MergeRequest(await CheckAllAsync(), Target))).Status);
        Assert.Equal(OperationStatus.Done, (await NewUnmerger(copying).UnmergeAsync(_f.Library, Assert.Single(await ActiveAsync()))).Status);

        foreach (var (path, hash) in originals)
        {
            Assert.Equal(hash, await ContentHasher.HashFileAsync(path));
        }

        Assert.False(File.Exists(Path.Combine(_f.Paths.Root, Target)));
    }

    [Fact]
    public async Task Unmerge_WaitsForAPendingBatch_BeforeWritingAnything()
    {
        await _f.BuildAsync();
        var check = await CheckAllAsync();
        var hair = check with { Included = [.. check.Included.Where(f => f.RelativePath.StartsWith(@"CC\Hair\", StringComparison.Ordinal))] };
        await NewMerger().MergeAsync(_f.Library, new MergeRequest(hair, @"Mods\CC\Hair\hair_merged.package"));
        var active = Assert.Single(await ActiveAsync());
        using var crashing = _f.NewJournal(afterStep: _ => throw new SimulatedCrashException());
        await Assert.ThrowsAsync<SimulatedCrashException>(async () =>
            await crashing.RunAsync(_f.Library, OperationPlanner.Disable(_f.Paths, await _f.FilesAsync("lamp.package"))));

        var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => NewUnmerger().UnmergeAsync(_f.Library, active));

        Assert.Contains("didn't finish", refused.Reasons[0], StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_f.Journal.MergeRoot, active.Record.Key)));
    }

    [Fact]
    public async Task Unmerge_OfADisabledMerge_PutsTheOriginalsInModsDisabled()
    {
        await _f.BuildAsync();
        var check = await CheckAllAsync();
        var hair = check with { Included = [.. check.Included.Where(f => f.RelativePath.StartsWith(@"CC\Hair\", StringComparison.Ordinal))] };
        await NewMerger().MergeAsync(_f.Library, new MergeRequest(hair, @"Mods\CC\Hair\hair_merged.package"));
        await _f.Journal.RunAsync(_f.Library, OperationPlanner.Disable(_f.Paths, await _f.FilesAsync(@"CC\Hair\hair_merged.package")));
        await _f.RescanAsync();
        var active = Assert.Single(await ActiveAsync());
        Assert.True(active.File.Disabled);

        await NewUnmerger().UnmergeAsync(_f.Library, active);

        Assert.True(File.Exists(_f.Disabled(@"CC\Hair\bob.package")));
        Assert.True(File.Exists(_f.Disabled(@"CC\Hair\braids.package")));
        Assert.False(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
    }

    [Fact]
    public async Task TheArchiveCheck_CatchesAnEntryThatDiffers()
    {
        await _f.BuildAsync();
        var zip = Path.Combine(_f.TrashRoot, "..", "check.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            await using var entry = archive.CreateEntry("Mods/lamp.package").Open();
            await entry.WriteAsync(new byte[] { 1, 2, 3 });
        }

        var originals = new[]
        {
            new MergeFileRecord(@"Mods\lamp.package", await ContentHasher.HashFileAsync(_f.Mods("lamp.package")), 1),
            new MergeFileRecord(@"Mods\sofa.package", "00", 1),
        };

        var problems = await Merger.VerifyArchiveAsync(zip, originals, CancellationToken.None);

        Assert.Equal(2, problems.Count);
        Assert.Contains("isn't the same", problems[0], StringComparison.Ordinal);
        Assert.Contains("missing", problems[1], StringComparison.Ordinal);
    }

    private async Task<Dictionary<string, string>> HashModsAsync()
    {
        var hashes = new Dictionary<string, string>();
        foreach (var file in Directory.EnumerateFiles(_f.Paths.Mods, "*.package", SearchOption.AllDirectories))
        {
            hashes[file] = await ContentHasher.HashFileAsync(file);
        }

        return hashes;
    }

    private sealed class SimulatedCrashException : Exception;

    [Fact]
    public void Find_NeverGivesOneMergesFile_ToAnotherMergeWithTheSameName()
    {
        // Two merges with the default name in different folders; only the older one's file is in Mods (the newer was
        // undone). The newer must not claim it by name: Unmerge would then restore the wrong originals.
        var older = new MergeRecord(1, "a", 1, @"Mods\Hair\Hair_merged.package", "aaa", 10, DateTime.UtcNow.AddDays(-1), []);
        var newer = new MergeRecord(2, "b", 2, @"Mods\Tops\Hair_merged.package", "bbb", 10, DateTime.UtcNow, []);
        var olderFile = Indexed(1, @"Hair\Hair_merged.package", "aaa");

        var found = Assert.Single(ActiveMerge.Find([newer, older], [olderFile]));
        Assert.Equal(1, found.Record.Id);
        Assert.False(found.Changed);

        // Edited in place (new hash): still the older merge's, matched at its own path.
        var edited = Indexed(1, @"Hair\Hair_merged.package", "ccc");
        var changed = Assert.Single(ActiveMerge.Find([newer, older], [edited]));
        Assert.Equal(1, changed.Record.Id);
        Assert.True(changed.Changed);
    }

    [Fact]
    public void Find_MatchesByHash_ThenByName_AsChanged()
    {
        var merge = new MergeRecord(1, "k", 1, @"Mods\CC\x_merged.package", "abc", 10, DateTime.UtcNow, []);
        var exact = Indexed(1, @"Moved\x_merged.package", "abc");
        var renamedTool = Indexed(2, @"CC\x_merged.package", "def");

        Assert.False(Assert.Single(ActiveMerge.Find([merge], [renamedTool, exact])).Changed);
        Assert.True(Assert.Single(ActiveMerge.Find([merge], [renamedTool])).Changed);
        Assert.Empty(ActiveMerge.Find([merge], [Indexed(3, "other.package", "zzz")]));
    }

    private static IndexedFile Indexed(long id, string path, string hash) => new(
        id, path, 10, DateTime.UtcNow, FileKind.Package, 0, hash, Core.Classification.FileClassification.Unknown,
        FileProblems.None, null, null, DateTime.UtcNow);

    /// <summary>A package whose resources are zlib-compressed, as most real CC is: the merge copies them raw.</summary>
    private static async Task SaveZLibPackageAsync(string path)
    {
        var package = new DataBasePackedFile();
        await using (package)
        {
            var body = new byte[4096];
            for (var i = 0; i < body.Length; i++)
            {
                body[i] = (byte)(i % 7);
            }

            await package.SetAsync(new ResourceKey((ResourceType)ResourceTypes.CasPart, 0, PackageBuilder.NextInstance()), CasPartWriter.Write(2, CasPartWriter.CurrentVersion), CompressionMode.ForceZLib);
            await package.SetAsync(new ResourceKey((ResourceType)0x0BADF00D, 0, PackageBuilder.NextInstance()), body, CompressionMode.ForceZLib);
            await package.SaveAsAsync(path);
        }
    }

    /// <summary>Every resource of the packages, decompressed, by key.</summary>
    private static async Task<Dictionary<Tgi, string>> ReadAllAsync(IEnumerable<string> paths)
    {
        var all = new Dictionary<Tgi, string>();
        foreach (var path in paths)
        {
            var package = await DataBasePackedFile.FromPathAsync(path, forReadOnly: true);
            await using (package)
            {
                foreach (var key in await package.GetKeysAsync())
                {
                    all.Add(new Tgi((uint)key.Type, key.Group, key.FullInstance), Convert.ToHexString((await package.GetAsync(key)).Span));
                }
            }
        }

        return all;
    }
}
