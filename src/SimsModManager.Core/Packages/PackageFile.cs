using LlamaLogic.Packages;

namespace SimsModManager.Core.Packages;

/// <summary>
/// A package opened for reading the way every reader in the app must: <see cref="FileShare.Delete"/> lets the
/// journal move or trash the file while it's being read (the details pane, a thumbnail or a merge check may still
/// be reading the package the user just picked when they press Delete). LlamaLogic's own <c>FromPathAsync</c> shares
/// only reading, and the move then fails as "in use". Dispose it to close the file.
/// </summary>
public sealed class PackageFile : IAsyncDisposable
{
    private readonly FileStream _stream;

    private PackageFile(FileStream stream, DataBasePackedFile package)
    {
        _stream = stream;
        Package = package;
    }

    public DataBasePackedFile Package { get; }

    public static async Task<PackageFile> OpenReadAsync(string path, CancellationToken ct = default)
    {
        var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read | FileShare.Delete,
            Options = FileOptions.Asynchronous,
        });

        try
        {
            return new PackageFile(stream, await DataBasePackedFile.FromStreamAsync(stream, ct).ConfigureAwait(false));
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Package.DisposeAsync().ConfigureAwait(false);
        await _stream.DisposeAsync().ConfigureAwait(false);
    }
}
