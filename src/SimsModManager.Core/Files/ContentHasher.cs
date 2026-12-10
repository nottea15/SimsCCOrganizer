using System.Buffers;
using System.IO.Hashing;

namespace SimsModManager.Core.Files;

/// <summary>
/// Hashes whole files with XxHash128: not cryptographic, but extremely fast and collision-safe enough to
/// find exact duplicates among tens of thousands of files.
/// </summary>
public static class ContentHasher
{
    private const int BufferSize = 1 << 20; // 1 MiB

    /// <summary>
    /// Opened like every reader in the app: <see cref="FileShare.Delete"/> lets the journal move or trash the file while it
    /// is being hashed, instead of the move failing as "in use".
    /// </summary>
    internal static FileStream OpenRead(string path) => new(path, new FileStreamOptions
    {
        Mode = FileMode.Open,
        Access = FileAccess.Read,
        Share = FileShare.Read | FileShare.Delete,
        BufferSize = 0, // we do our own buffering
        Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
    });

    public static async Task<string> HashFileAsync(string path, CancellationToken ct = default)
    {
        var stream = OpenRead(path);

        // `await using (x.ConfigureAwait(false))` so even the async dispose doesn't hop back to the UI thread.
        await using (stream.ConfigureAwait(false))
        {
            return await HashStreamAsync(stream, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The same hash over a stream read to its end (a zip entry, when an unmerge checks its archive).</summary>
    public static async Task<string> HashStreamAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var hasher = new XxHash128();

        // ArrayPool: rent a reusable buffer instead of allocating 1 MiB per file (less GC pressure).
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                hasher.Append(buffer.AsSpan(0, read));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return Convert.ToHexStringLower(hasher.GetCurrentHash());
    }
}
