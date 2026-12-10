using System.Globalization;
using System.IO.Compression;
using SimsModManager.Core.Game;

namespace SimsModManager.Core.Backups;

/// <summary>
/// Zips the whole Mods folder into the app's backups folder before a big change (Organize's "Create backup first").
/// Reads Mods only; the one file it writes is its own zip.
/// </summary>
/// <remarks>
/// The zip is written as "<c>….zip.partial</c>" and renamed when complete, so a finished name always means a
/// complete backup. A cancelled or failed backup deletes its own partial file. That rename and delete are the one
/// exception to CLAUDE.md rule 3 (all moves and deletes go through the journal), allowed because they touch only
/// this class's own file inside the backups folder, never a user's file; <see cref="OwnFile"/> checks that.
/// </remarks>
public static class ModsBackup
{
    /// <summary>Kept free on the backup drive beyond the zip itself.</summary>
    public const long SpareBytes = 64L * 1024 * 1024;

    private const string PartialSuffix = ".partial";
    private const int BufferSize = 1024 * 1024;

    // Progress<T> posts every report to the UI thread: one per 16 MB (and one at the end) is plenty for a bar.
    private const long ReportEveryBytes = 16L * 1024 * 1024;

    // The range a zip entry's time can hold (MS-DOS dates); a file dated outside it would fail the whole backup.
    private static readonly DateTime FirstZipTime = new(1980, 1, 1, 0, 0, 0);
    private static readonly DateTime LastZipTime = new(2107, 12, 31, 23, 59, 58);

    /// <summary>Free bytes on the drive that holds the backups folder, or null if it can't be told.</summary>
    public static long? FreeSpace(BackupOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(options.BackupsRoot));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Zips every file under Mods (stored with paths relative to Mods) into a new "Mods backup &lt;time&gt;.zip" and
    /// returns its full path. Refuses up front, with an <see cref="IOException"/>, if the drive is too full.
    /// Cancelling stops between chunks and removes the partial zip.
    /// </summary>
    public static Task<string> CreateAsync(
        GamePaths paths, BackupOptions options, TimeProvider time, IProgress<BackupProgress>? progress = null, CancellationToken ct = default) =>
        CreateAsync(paths, options, time, FreeSpace, progress, ct);

    internal static Task<string> CreateAsync(
        GamePaths paths, BackupOptions options, TimeProvider time, Func<BackupOptions, long?> freeSpace,
        IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);

        // Zipping gigabytes is CPU and disk work: off the caller's (UI) thread.
        return Task.Run(() => Create(paths, options, time, freeSpace, progress, ct), ct);
    }

    private static string Create(
        GamePaths paths, BackupOptions options, TimeProvider time, Func<BackupOptions, long?> freeSpace,
        IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(paths.Mods))
        {
            throw new DirectoryNotFoundException($"There is no Mods folder at {paths.Mods}.");
        }

        if (IsInside(options.BackupsRoot, paths.Root))
        {
            // The one file this class writes must never land in the game folder (rule 1), nor be zipped into itself.
            throw new InvalidOperationException($"The backups folder {options.BackupsRoot} is inside the Sims 4 folder {paths.Root}.");
        }

        var files = Directory.EnumerateFiles(paths.Mods, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .ToList();
        var total = files.Sum(f => f.Length);
        if (freeSpace(options) is { } free && free < total + SpareBytes)
        {
            throw new IOException(
                $"There isn't enough free space for the backup: it needs about {FormatSize(total)}, and the drive has {FormatSize(free)} free.");
        }

        Directory.CreateDirectory(options.BackupsRoot);
        var target = FreeName(options, time);
        var partial = target + PartialSuffix;
        long done = 0, reported = 0;
        try
        {
            using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var buffer = new byte[BufferSize];
                for (var i = 0; i < files.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var file = files[i];
                    var entry = zip.CreateEntry(Path.GetRelativePath(paths.Mods, file.FullName).Replace('\\', '/'), CompressionLevel.Fastest);
                    entry.LastWriteTime = ZipTime(file.LastWriteTime);

                    // FileShare.ReadWrite: a file some other program has open is still read rather than refused.
                    using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize);
                    using var destination = entry.Open();
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        destination.Write(buffer, 0, read);
                        done += read;
                        if (done - reported >= ReportEveryBytes)
                        {
                            reported = done;
                            progress?.Report(new BackupProgress(done, total, i, files.Count));
                        }
                    }

                    if (done - reported >= ReportEveryBytes || i == files.Count - 1)
                    {
                        reported = done;
                        progress?.Report(new BackupProgress(done, total, i + 1, files.Count));
                    }
                }
            }

            // A cancel that came in while the last file or the zip's directory was written still counts: the caller
            // must not go on as if the user hadn't asked to stop.
            ct.ThrowIfCancellationRequested();
            File.Move(OwnFile(options, partial), OwnFile(options, target), overwrite: false);
            return target;
        }
        catch
        {
            DeletePartial(options, partial);
            throw;
        }
    }

    /// <summary>"Mods backup 2026-12-10 14-30-05.zip", with " (2)" if a backup was made in the same second.</summary>
    private static string FreeName(BackupOptions options, TimeProvider time)
    {
        var stamp = time.GetLocalNow().ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? $"Mods backup {stamp}.zip" : $"Mods backup {stamp} ({n}).zip";
            var path = Path.Combine(options.BackupsRoot, name);
            if (!File.Exists(path) && !File.Exists(path + PartialSuffix))
            {
                return path;
            }
        }
    }

    private static void DeletePartial(BackupOptions options, string partial)
    {
        try
        {
            if (File.Exists(partial))
            {
                File.Delete(OwnFile(options, partial));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left behind: it is only our own unfinished zip, and the error that got us here matters more.
        }
    }

    /// <summary>The guard for the rule-3 exception: only a "Mods backup …" file directly in the backups folder.</summary>
    private static string OwnFile(BackupOptions options, string path)
    {
        var full = Path.GetFullPath(path);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.BackupsRoot));
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(full) ?? ""), folder, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(full).StartsWith("Mods backup ", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The backup may only change its own files in {folder}, not {full}.");
        }

        return full;
    }

    private static DateTime ZipTime(DateTime time) =>
        time < FirstZipTime ? FirstZipTime : time > LastZipTime ? LastZipTime : time;

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or somewhere under it.</summary>
    private static bool IsInside(string path, string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB" : $"{bytes / (double)(1L << 20):0} MB";
}
