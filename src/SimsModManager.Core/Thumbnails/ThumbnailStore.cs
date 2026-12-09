using Microsoft.Extensions.Logging;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Thumbnails;

/// <summary>
/// Thumbnail images extracted from packages, cached on disk so each package is opened once, not on every scroll.
/// Keyed by the file's content hash, so a moved or renamed file keeps its cache entry and an edited one gets a new
/// one. The folder belongs to the app (never the user's Mods), and stale entries are harmless, so plain writes are
/// fine here: the operation journal is only for the user's files.
/// </summary>
public sealed partial class ThumbnailStore(string folder, ILogger<ThumbnailStore>? logger = null)
{
    /// <summary>Bump when extraction changes, so old cache entries are ignored rather than trusted.</summary>
    public const int FormatVersion = 1;

    public string Folder { get; } = folder;

    /// <summary><c>%LocalAppData%\SimsModManager\thumbs</c>, next to the index database.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimsModManager", "thumbs");

    /// <summary>
    /// The thumbnail of the package at <paramref name="fullPath"/> as PNG/JPEG bytes, or null when it has none or
    /// can't be read. Never throws except on cancellation. Without a content hash nothing is cached.
    /// </summary>
    public async Task<byte[]?> GetAsync(string fullPath, string? contentHash, CancellationToken ct = default)
    {
        var image = contentHash is null ? null : Path.Combine(Folder, $"v{FormatVersion}-{contentHash}.img");
        var none = contentHash is null ? null : Path.Combine(Folder, $"v{FormatVersion}-{contentHash}.none");

        if (none is not null && File.Exists(none))
        {
            return null;
        }

        if (image is not null && await TryReadCachedAsync(image, ct).ConfigureAwait(false) is { } cached)
        {
            return cached;
        }

        byte[]? extracted;
        try
        {
            extracted = await PackageDetailsReader.ReadThumbnailAsync(fullPath, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Locked, missing or corrupt: no thumbnail this time. Not remembered, because a locked file may be fine later.
            if (logger is not null)
            {
                LogExtractFailed(logger, fullPath, e.Message);
            }

            return null;
        }

        if (image is not null && none is not null)
        {
            await TryWriteAsync(extracted is null ? none : image, extracted ?? [], ct).ConfigureAwait(false);
        }

        return extracted;
    }

    private static async Task<byte[]?> TryReadCachedAsync(string path, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return ImageFormat.IsComplete(bytes) ? bytes : null; // cut short by a crash: extract again
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // being written by a parallel request, or not ours to read: extract from the package instead
        }
    }

    private async Task TryWriteAsync(string path, byte[] bytes, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another request for the same file got there first, or the disk is full: the cache is only an optimization.
            if (logger is not null)
            {
                LogCacheWriteFailed(logger, path, e.Message);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "No thumbnail from {Path}: {Reason}")]
    private static partial void LogExtractFailed(ILogger logger, string path, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Couldn't cache a thumbnail at {Path}: {Reason}")]
    private static partial void LogCacheWriteFailed(ILogger logger, string path, string reason);
}
