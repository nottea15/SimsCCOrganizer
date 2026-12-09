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

    public static async Task<string> HashFileAsync(string path, CancellationToken ct = default)
    {
        var hasher = new XxHash128();

        // ArrayPool: rent a reusable buffer instead of allocating 1 MiB per file (less GC pressure).
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            var stream = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.Read,
                BufferSize = 0, // we do our own buffering
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            });

            // `await using (x.ConfigureAwait(false))` so even the async dispose doesn't hop back to the UI thread.
            await using (stream.ConfigureAwait(false))
            {
                int read;
                while ((read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
                {
                    hasher.Append(buffer.AsSpan(0, read));
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return Convert.ToHexStringLower(hasher.GetCurrentHash());
    }
}
