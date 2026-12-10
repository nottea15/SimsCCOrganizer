using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.App.Services;
using SimsModManager.Core.Data;

namespace SimsModManager.App.ViewModels;

/// <summary>One copy in a Duplicates group: where it is, its size and date, and whether it stays or goes.</summary>
public sealed partial class DuplicateCardViewModel : ViewModelBase, IDisposable
{
    // The library card's size: the cache then hands both the same bitmap instead of decoding a second one.
    public const int ThumbnailWidth = CardViewModel.ThumbnailWidth;

    private readonly DuplicateGroupViewModel _group;
    private CancellationTokenSource? _loading;
    private ThumbnailLease? _lease;

    internal DuplicateCardViewModel(DuplicateGroupViewModel group, IndexedFile file, LibraryItem? item, bool isNewer, TimeZoneInfo zone)
    {
        _group = group;
        File = file;
        Item = item;
        IsNewer = isNewer;

        var separator = file.RelativePath.LastIndexOf('\\');
        FileName = file.RelativePath[(separator + 1)..];
        var root = file.Disabled ? Core.Game.GamePaths.DisabledFolderName : "Mods";
        FolderText = separator < 0 ? root + "\\" : $"{root}\\{file.RelativePath[..separator]}\\";

        var culture = CultureInfo.CurrentCulture;
        var size = Formatting.FileSize(file.SizeBytes, culture);
        string Date(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString("d", culture);

        // A version's own date tells old from new; for identical copies, when it arrived is what's useful.
        MetaText = group.IsVersion
            ? $"{size} · file date {Date(file.LastWriteUtc)}"
            : file.Disabled ? $"{size} · disabled" : $"{size} · added {Date(file.FirstSeenUtc)}";
    }

    public IndexedFile File { get; }
    public LibraryItem? Item { get; }
    public string FileName { get; }
    public string FolderText { get; }
    public string MetaText { get; }
    public string ToolTip => FolderText + FileName;

    /// <summary>The latest file date of its version group ("newer" in green).</summary>
    public bool IsNewer { get; }

    public CategoryStyle Style => _group.Style;
    public string Tag => _group.Tag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeep), nameof(IsTrash), nameof(IsUndecided), nameof(BadgeText), nameof(ActionText), nameof(HasAction))]
    public partial DuplicateCardState State { get; private set; }

    /// <summary>Why this copy stays: "original name · organized folder", "picked by you"…</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWhy))]
    public partial string WhyText { get; private set; } = "";

    public bool HasWhy => IsKeep && WhyText.Length > 0;
    public bool IsKeep => State == DuplicateCardState.Keep;
    public bool IsTrash => State == DuplicateCardState.Trash;
    public bool IsUndecided => State == DuplicateCardState.Undecided;

    public string BadgeText => State switch
    {
        DuplicateCardState.Keep => "KEEP",
        DuplicateCardState.Trash => "→ TRASH",
        _ => "UNDECIDED",
    };

    public string ActionText => State switch
    {
        DuplicateCardState.Trash => "Keep this one instead",
        DuplicateCardState.Undecided => "Keep this one",
        _ => "",
    };

    public bool HasAction => !IsKeep;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    public partial Bitmap? Thumbnail { get; private set; }

    public bool HasThumbnail => Thumbnail is not null;

    [RelayCommand]
    private void Keep() => _group.Pick(this);

    internal void Show(DuplicateCardState state, string why)
    {
        State = state;
        WhyText = why;
    }

    internal void LoadThumbnail(IThumbnailCache thumbnails)
    {
        if (_loading is not null || Item is not { IsReadablePackage: true } item)
        {
            return; // loading or loaded already, or nothing to show
        }

        _loading = new CancellationTokenSource();
        _ = LoadAsync(thumbnails, item, _loading.Token);
    }

    private async Task LoadAsync(IThumbnailCache thumbnails, LibraryItem item, CancellationToken ct)
    {
        try
        {
            var lease = await thumbnails.AcquireAsync(item, ThumbnailWidth, ct);
            if (ct.IsCancellationRequested)
            {
                lease?.Dispose(); // the page reloaded while it loaded
                return;
            }

            _lease = lease;
            Thumbnail = lease?.Bitmap;
        }
        catch (OperationCanceledException)
        {
            // The page reloaded.
        }
    }

    public void Dispose()
    {
        _loading?.Cancel();
        Thumbnail = null;
        _lease?.Dispose();
        _lease = null;
    }
}
