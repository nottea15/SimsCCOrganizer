using System.IO.Compression;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Game;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Backups;

/// <summary>The Mods backup: a complete zip under its final name, or nothing at all.</summary>
public sealed class ModsBackupTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly GamePaths _paths;
    private readonly BackupOptions _options;
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 12, 10, 14, 30, 5, TimeSpan.Zero));

    public ModsBackupTests()
    {
        _paths = new GamePaths(_temp.Combine("The Sims 4"));
        _options = new BackupOptions(_temp.Combine("backups"));
        Write(@"CAS\Hair\bob.package", 3_000);
        Write("Resource.cfg", 40);
        Write(@"SCRIPTS!!\mc_cmd_center.ts4script", 20_000);
    }

    public void Dispose() => _temp.Dispose();

    private void Write(string relative, int bytes)
    {
        var path = Path.Combine(_paths.Mods, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _paths.Mods);
        File.WriteAllBytes(path, [.. Enumerable.Range(0, bytes).Select(i => (byte)(i * 7))]);
    }

    private string[] BackupFolder() => [.. Directory.GetFiles(_options.BackupsRoot).Select(Path.GetFileName).OfType<string>()];

    [Fact]
    public async Task Backup_ZipsEveryFileUnderMods_WithItsPath_AndReportsProgressToTheEnd()
    {
        var reports = new List<BackupProgress>();

        var zipPath = await ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, new SyncProgress<BackupProgress>(reports.Add), CancellationToken.None);

        Assert.Equal(Path.Combine(_options.BackupsRoot, "Mods backup 2026-12-10 14-30-05.zip"), zipPath);
        Assert.Equal(["Mods backup 2026-12-10 14-30-05.zip"], BackupFolder()); // no .partial left
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Equal(["CAS/Hair/bob.package", "Resource.cfg", "SCRIPTS!!/mc_cmd_center.ts4script"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        using var entry = zip.GetEntry("CAS/Hair/bob.package")?.Open() ?? throw new InvalidOperationException("missing entry");
        using var copy = new MemoryStream();
        await entry.CopyToAsync(copy);
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(_paths.Mods, @"CAS\Hair\bob.package")), copy.ToArray());
        Assert.Equal(new BackupProgress(23_040, 23_040, 3, 3), reports[^1]);
    }

    [Fact]
    public async Task TwoBackupsInOneSecond_GetDifferentNames()
    {
        await ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, null, CancellationToken.None);
        var second = await ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, null, CancellationToken.None);

        Assert.EndsWith("Mods backup 2026-12-10 14-30-05 (2).zip", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_LeavesNoZipBehind()
    {
        using var cancel = new CancellationTokenSource();
        var progress = new SyncProgress<BackupProgress>(_ => cancel.Cancel());
        Write("big.package", 40 * 1024 * 1024); // past the first progress report

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, progress, cancel.Token));

        Assert.Empty(BackupFolder());
    }

    [Fact]
    public async Task CancellingAfterTheLastFile_StillLeavesNoZipBehind()
    {
        // The click lands while the bar shows 100%: the zip is complete, but the user said stop, so nothing may follow.
        using var cancel = new CancellationTokenSource();
        var progress = new SyncProgress<BackupProgress>(p =>
        {
            if (p.FilesDone == p.FilesTotal)
            {
                cancel.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, progress, cancel.Token));

        Assert.Empty(BackupFolder());
    }

    [Theory]
    [InlineData(1970)]
    [InlineData(1601)]
    public async Task AFileDatedBeforeZipTimes_IsStillBackedUp(int year)
    {
        // Zip timestamps start in 1980; some extractors leave files dated 1970 or 1601.
        File.SetLastWriteTimeUtc(Path.Combine(_paths.Mods, "Resource.cfg"), new DateTime(year, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        var zipPath = await ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, null, CancellationToken.None);

        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Equal(1980, zip.GetEntry("Resource.cfg")?.LastWriteTime.Year);
    }

    [Fact]
    public async Task ABackupsFolderInsideTheSims4Folder_IsRefused()
    {
        var inside = new BackupOptions(Path.Combine(_paths.Root, "backups"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ModsBackup.CreateAsync(_paths, inside, _time, _ => long.MaxValue, null, CancellationToken.None));

        Assert.False(Directory.Exists(inside.BackupsRoot));
    }

    [Fact]
    public async Task ATooFullDrive_IsRefusedBeforeWritingAnything()
    {
        var refused = await Assert.ThrowsAsync<IOException>(() => ModsBackup.CreateAsync(_paths, _options, _time, _ => 1_000_000, null, CancellationToken.None));

        Assert.Contains("free space", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_options.BackupsRoot));
    }

    [Fact]
    public async Task AFileThatCantBeRead_FailsTheBackup_AndRemovesThePartialZip()
    {
        var locked = Path.Combine(_paths.Mods, "Resource.cfg");
        await using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => ModsBackup.CreateAsync(_paths, _options, _time, _ => long.MaxValue, null, CancellationToken.None));
        }

        Assert.Empty(BackupFolder());
    }

    /// <summary>Progress&lt;T&gt; posts to the thread pool; tests need the reports in order and at once.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
