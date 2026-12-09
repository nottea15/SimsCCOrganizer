using Avalonia.Media.Imaging;

namespace SimsModManager.App.Services;

/// <summary>
/// A borrowed bitmap. The cache never disposes a bitmap while a lease on it is open, so a card can't end up
/// drawing a freed image. Dispose the lease exactly when the bitmap is no longer shown.
/// </summary>
public sealed class ThumbnailLease(Bitmap bitmap, Action release) : IDisposable
{
    private Action? _release = release;

    public Bitmap Bitmap { get; } = bitmap;

    public void Dispose()
    {
        // Idempotent: a second Dispose must not release someone else's lease count.
        Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
