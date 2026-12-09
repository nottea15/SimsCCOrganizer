using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Services;

/// <summary>
/// Decoded thumbnails for the library. A lease keeps its bitmap alive; dispose it when the card or panel stops
/// showing it, and the cache may then free the bitmap.
/// </summary>
public interface IThumbnailCache
{
    /// <summary>The item's thumbnail decoded at <paramref name="width"/> pixels, or null when it has none.</summary>
    Task<ThumbnailLease?> AcquireAsync(LibraryItem item, int width, CancellationToken ct);
}
