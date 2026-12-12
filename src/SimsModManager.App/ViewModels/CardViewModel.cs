using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SimsModManager.App.Services;
using SimsModManager.Core.Classification;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One card in the grid. Kept across regrouping and resizing (the library caches one per item), so selection and
/// a loaded thumbnail survive. The thumbnail loads while the card is on screen and is released when it scrolls away.
/// </summary>
public sealed partial class CardViewModel(LibraryItem item, LibraryViewModel owner, IThumbnailCache thumbnails) : ViewModelBase, IDisposable
{
    /// <summary>Decode width in pixels: cards are ~150–220 px wide, and 1.5× covers high-DPI screens.</summary>
    public const int ThumbnailWidth = 256;

    private int _realized;
    private CancellationTokenSource? _loading;
    private ThumbnailLease? _lease;

    public LibraryItem Item { get; } = item;
    public LibraryViewModel Owner { get; } = owner;

    public string Name => Item.DisplayName;
    public string Tag => Item.Tag;

    /// <summary>The emoji shown when there is no thumbnail (what the file is).</summary>
    public string Icon => ItemIcons.Of(Item.File.Kind, Item.DetectedKey, Item.File.Problems);
    public CategoryStyle Style => Item.Style;
    public string SizeText => Formatting.FileSize(Item.File.SizeBytes, CultureInfo.CurrentCulture);
    public bool IsDuplicate => Item.IsDuplicate;
    public bool IsMerged => Item.IsMerged;
    public string MergedText => $"MERGED · {Item.MergedFrom:N0}";
    public bool HasProblem => Item.HasProblem;
    public bool IsDisabled => Item.IsDisabled;
    public bool IsScript => Item.File.Classification.Category == Category.ScriptMod;
    public string ToolTip => Item.RootRelativePath;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    /// <summary>A running batch is changing this file: the card dims (no spinner: a hidden one would cost every card three controls).</summary>
    [ObservableProperty]
    public partial bool IsChanging { get; internal set; }

    /// <summary>The lock icon, and its tooltip (why it's locked).</summary>
    [ObservableProperty]
    public partial bool IsLocked { get; private set; }

    [ObservableProperty]
    public partial string? LockTip { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    public partial Bitmap? Thumbnail { get; private set; }

    public bool HasThumbnail => Thumbnail is not null;

    /// <summary>
    /// Takes the lock state from <paramref name="current"/>: the newest item for this file. A card outlives reloads
    /// that don't change the file, so its own <see cref="Item"/> may be an older object.
    /// </summary>
    internal void ShowLock(LibraryItem current)
    {
        IsLocked = current.IsLocked;
        LockTip = current.IsLocked ? current.LockTip : null;
    }

    /// <summary>For tests: the current thumbnail load, if any.</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Counted, because during a rebuild the same card can briefly sit in an old row being cleared and a new row
    /// being created: the thumbnail is kept until the last one lets go.
    /// </summary>
    internal void Realize()
    {
        if (_realized++ > 0)
        {
            return;
        }

        if (!Item.IsReadablePackage)
        {
            return; // nothing to show but the placeholder, and no reason to open the file on every scroll
        }

        _loading = new CancellationTokenSource();
        Loading = LoadThumbnailAsync(_loading.Token);
    }

    internal void Unrealize()
    {
        if (_realized == 0 || --_realized > 0)
        {
            return;
        }

        ReleaseThumbnail();
    }

    /// <summary>Drops the thumbnail whatever the realize count (the item left the library).</summary>
    public void Dispose()
    {
        _realized = 0;
        ReleaseThumbnail();
    }

    private void ReleaseThumbnail()
    {
        if (_loading is { } loading)
        {
            // The load may still hold the token, so the source is disposed only once the load has finished.
            loading.Cancel();
            _ = Loading.ContinueWith(_ => loading.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            _loading = null;
        }

        Thumbnail = null; // stop showing it before giving it back
        _lease?.Dispose();
        _lease = null;
    }

    private async Task LoadThumbnailAsync(CancellationToken ct)
    {
        try
        {
            var lease = await thumbnails.AcquireAsync(Item, ThumbnailWidth, ct);
            if (ct.IsCancellationRequested)
            {
                lease?.Dispose(); // scrolled away while loading
                return;
            }

            _lease = lease;
            Thumbnail = lease?.Bitmap;
        }
        catch (OperationCanceledException)
        {
            // Scrolled away.
        }
    }
}
