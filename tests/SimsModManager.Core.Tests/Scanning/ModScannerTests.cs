using SimsModManager.Core.Classification;
using SimsModManager.Core.Game;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Scanning;

public sealed class ModScannerTests
{
    /// <summary>Builds a small, deliberately messy Mods folder covering every problem type.</summary>
    private static async Task<GamePaths> BuildMessyFolderAsync(TempDirectory temp)
    {
        var paths = new GamePaths(temp.Combine("The Sims 4"));
        var mods = paths.Mods;
        Directory.CreateDirectory(mods);
        await File.WriteAllTextAsync(paths.ResourceCfg, "PackedFile *.package\nPackedFile */*.package\nPackedFile */*/*.package");

        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(Path.Combine(mods, "CAS", "hair.package"));
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(mods, "BB", "sofa.package"));
        await new PackageBuilder().AddTuning().SaveAsync(Path.Combine(mods, "Gameplay", "tuning.package"));

        // Exact duplicate of hair.package in another folder.
        Directory.CreateDirectory(Path.Combine(mods, "new stuff"));
        File.Copy(Path.Combine(mods, "CAS", "hair.package"), Path.Combine(mods, "new stuff", "hair (1).package"));

        // Two different packages overriding the same object (TGI conflict).
        var sharedInstance = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(sharedInstance).SaveAsync(Path.Combine(mods, "override_a.package"));
        await new PackageBuilder().AddObject(sharedInstance).AddStringTable().SaveAsync(Path.Combine(mods, "override_b.package"));

        ScriptBuilder.Save(Path.Combine(mods, "ScriptOk", "good.ts4script"), "good_mod");
        ScriptBuilder.Save(Path.Combine(mods, "Scripts", "old", "deep.ts4script"), "deep_mod");     // depth 2: too deep
        await new PackageBuilder().AddCasPart(6).SaveAsync(Path.Combine(mods, "a", "b", "c", "d", "deep.package")); // depth 4 > 2

        await File.WriteAllTextAsync(Path.Combine(mods, "sim.trayitem"), "tray");
        await File.WriteAllBytesAsync(Path.Combine(mods, "download.zip"), [0x50, 0x4B, 0x05, 0x06, .. new byte[18]]);
        await File.WriteAllTextAsync(Path.Combine(mods, "broken.package"), "truncated download");
        await File.WriteAllBytesAsync(Path.Combine(mods, "empty.package"), []);
        await File.WriteAllTextAsync(Path.Combine(mods, "readme.txt"), "thanks for downloading");
        return paths;
    }

    [Fact]
    public async Task Scan_ClassifiesAndFlagsEverything()
    {
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);

        var result = await ModScanner.ScanAsync(paths);
        ModFile Get(string relative) => Assert.Single(result.Files, f => f.RelativePath == relative);

        Assert.Equal(2, result.MaxPackageDepth);
        Assert.Equal(15, result.Files.Count);

        Assert.Equal(Category.CreateASim, Get(@"CAS\hair.package").Classification.Category);
        Assert.Equal(CasSubcategory.Hair, Get(@"CAS\hair.package").Classification.CasSubcategory);
        Assert.Equal(Category.BuildBuy, Get(@"BB\sofa.package").Classification.Category);
        Assert.Equal(Category.Tuning, Get(@"Gameplay\tuning.package").Classification.Category);
        Assert.Equal(Category.ScriptMod, Get(@"ScriptOk\good.ts4script").Classification.Category);
        Assert.Equal(FileProblems.None, Get(@"ScriptOk\good.ts4script").Problems);

        Assert.True(Get(@"Scripts\old\deep.ts4script").Problems.HasFlag(FileProblems.ScriptTooDeep));
        Assert.True(Get(@"a\b\c\d\deep.package").Problems.HasFlag(FileProblems.PackageTooDeep));
        Assert.True(Get("sim.trayitem").Problems.HasFlag(FileProblems.TrayFileInMods));
        Assert.True(Get("download.zip").Problems.HasFlag(FileProblems.UnextractedArchive));

        var broken = Get("broken.package");
        Assert.Equal(Category.Corrupt, broken.Classification.Category);
        Assert.True(broken.Problems.HasFlag(FileProblems.Corrupt));
        Assert.NotNull(broken.Error);

        Assert.True(Get("empty.package").Problems.HasFlag(FileProblems.EmptyFile));
        Assert.Equal(Category.Junk, Get("readme.txt").Classification.Category);
    }

    [Fact]
    public async Task Scan_FindsDuplicatesAndConflicts()
    {
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);

        var result = await ModScanner.ScanAsync(paths);

        var duplicate = Assert.Single(result.Duplicates);
        Assert.Equal([@"CAS\hair.package", @"new stuff\hair (1).package"], duplicate.Files.Select(f => f.RelativePath).Order());

        // The two override packages share 4 TGIs (OBJD, COBJ, object tuning, thumbnail); the duplicated hair doesn't count.
        Assert.Equal(4, result.Conflicts.Count);
        Assert.All(result.Conflicts, c => Assert.Equal(["override_a.package", "override_b.package"], c.Files.Select(f => f.RelativePath).Order()));
    }

    [Fact]
    public async Task Scan_ToolOnlyResources_AreNotConflicts()
    {
        // Regression (real CC): every package merged with Sims 4 Studio carries a manifest under the same fixed
        // key, with different contents. The game never reads it, so sharing it is not a conflict.
        using var temp = new TempDirectory();
        var paths = new GamePaths(temp.Combine("The Sims 4"));
        await new PackageBuilder().AddCasPart(8).Add(ResourceTypes.S4sMergedPackageManifest, 0, 0, [1, 2, 3])
            .SaveAsync(Path.Combine(paths.Mods, "slippers.package"));
        await new PackageBuilder().AddCasPart(6).Add(ResourceTypes.S4sMergedPackageManifest, 0, 0, [4, 5, 6, 7])
            .SaveAsync(Path.Combine(paths.Mods, "lingerie.package"));

        var result = await ModScanner.ScanAsync(paths);

        Assert.Empty(result.Conflicts);
    }

    [Fact]
    public async Task Scan_ReportsProgress()
    {
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);
        var reports = new List<ScanProgress>();

        // Progress<T> would post to a SynchronizationContext; a tiny synchronous IProgress keeps the test deterministic.
        await ModScanner.ScanAsync(paths, new ScanOptions { ProgressInterval = 1 }, new SyncProgress<ScanProgress>(reports.Add));

        // One periodic report per file (interval 1) plus the final summary report.
        Assert.Equal(16, reports.Count);
        Assert.Equal(15, reports.Count(r => r.CurrentPath is not null));
        var last = reports[^1];
        Assert.True(last.EnumerationComplete);
        Assert.Equal(15, last.FilesInspected);
    }

    [Fact]
    public async Task Scan_WithoutHashes_StillReportsConflicts()
    {
        // Regression (review finding): with no hashes every ContentHash is null, which used to hide all conflicts.
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);

        var result = await ModScanner.ScanAsync(paths, new ScanOptions { ComputeHashes = false });

        Assert.Empty(result.Duplicates); // can't know without hashes
        Assert.Equal(4, result.Conflicts.Count(c => c.Files.Any(f => f.RelativePath == "override_a.package")));
    }

    [Fact]
    public async Task Scan_CancelledMidScan_ThrowsInsteadOfMarkingFilesCorrupt()
    {
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);
        using var cts = new CancellationTokenSource();
        var options = new ScanOptions { ProgressInterval = 1, MaxDegreeOfParallelism = 1 };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ModScanner.ScanAsync(paths, options, new SyncProgress<ScanProgress>(_ => cts.Cancel()), cts.Token));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Scan_InvalidOptions_ThrowBeforeStarting(int value)
    {
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ModScanner.ScanAsync(paths, new ScanOptions { ProgressInterval = value }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ModScanner.ScanAsync(paths, new ScanOptions { MaxDegreeOfParallelism = value }));
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    [InlineData(0.99)]
    public async Task InspectFile_TruncatedRealPackage_IsCorrupt_NeverThrows(double keep)
    {
        using var temp = new TempDirectory();
        var full = temp.Combine("full.package");
        await new PackageBuilder().AddCasPart(2).AddObject().AddStringTable().SaveAsync(full);
        var bytes = await File.ReadAllBytesAsync(full);
        var truncated = temp.Combine("truncated.package");
        await File.WriteAllBytesAsync(truncated, bytes.AsSpan(0, (int)(bytes.Length * keep)).ToArray());

        var file = await ModScanner.InspectFileAsync(new FileInfo(truncated), temp.Path, disabled: false, 5, computeHash: true, CancellationToken.None);

        Assert.True(file.Problems.HasFlag(FileProblems.Corrupt));
        Assert.Equal(Category.Corrupt, file.Classification.Category);
    }

    [Fact]
    public async Task InspectFile_LockedFile_IsUnreadable_NotCorrupt()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("locked.package");
        await new PackageBuilder().AddCasPart(2).SaveAsync(path);

        ModFile file;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) // like another program holding it
        {
            file = await ModScanner.InspectFileAsync(new FileInfo(path), temp.Path, disabled: false, 5, computeHash: true, CancellationToken.None);
        }

        Assert.True(file.Problems.HasFlag(FileProblems.Unreadable));
        Assert.False(file.Problems.HasFlag(FileProblems.Corrupt));
        Assert.Equal(Category.Unknown, file.Classification.Category);
    }

    [Fact]
    public async Task ResourceCfg_Locked_FallsBackToDefault()
    {
        using var temp = new TempDirectory();
        var paths = new GamePaths(temp.Path);
        Directory.CreateDirectory(paths.Mods);
        await File.WriteAllTextAsync(paths.ResourceCfg, "PackedFile *.package");

        using (new FileStream(paths.ResourceCfg, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(ResourceCfg.DefaultMaxPackageDepth, await ResourceCfg.ReadMaxPackageDepthAsync(paths));
        }
    }

    [Fact]
    public async Task Scan_HonorsCancellation()
    {
        using var temp = new TempDirectory();
        var paths = await BuildMessyFolderAsync(temp);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModScanner.ScanAsync(paths, ct: cts.Token));
    }

    [Fact]
    public async Task Scan_MissingModsFolder_Throws()
    {
        using var temp = new TempDirectory();

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => ModScanner.ScanAsync(new GamePaths(temp.Combine("nope"))));
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        private readonly Lock _gate = new();

        public void Report(T value)
        {
            lock (_gate)
            {
                handler(value);
            }
        }
    }
}
