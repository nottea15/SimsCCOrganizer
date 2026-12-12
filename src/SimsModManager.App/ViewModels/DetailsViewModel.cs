using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.App.Services;
using SimsModManager.Core.Data;
using SimsModManager.Core.Packages;

namespace SimsModManager.App.ViewModels;

/// <summary>A row of the "package contents" table.</summary>
public sealed record ResourceRow(string Name, string Hex, string CountText, Color Dot);

/// <summary>
/// The right pane. For one selected item: name (the in-game one when the package has it), creator guess and its
/// evidence, category, package contents, problems, path, size and dates. For several: a count and total size.
/// What isn't in the index (name, contents, large thumbnail) loads after the pane appears, and a newer selection
/// cancels an older load.
/// </summary>
public sealed partial class DetailsViewModel(
    FileRepository files,
    IThumbnailCache thumbnails,
    ISystemShell shell,
    TimeProvider time,
    ILogger<DetailsViewModel> logger) : ViewModelBase, IDisposable
{
    public const int HeroWidth = 512;

    private CancellationTokenSource? _loading;
    private ThumbnailLease? _heroLease;

    /// <summary>For tests: the current background load.</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSingle), nameof(IsNone))]
    [NotifyCanExecuteChangedFor(nameof(RevealInExplorerCommand), nameof(CopyPathCommand), nameof(ToggleDisabledCommand), nameof(TrashCommand))]
    public partial LibraryItem? Item { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMultiple), nameof(IsNone))]
    public partial int SelectedCount { get; private set; }

    public bool IsNone => SelectedCount == 0;
    public bool IsSingle => Item is not null;
    public bool IsMultiple => SelectedCount > 1;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>"In-game name" once the package's own name was found; otherwise the title is the cleaned file name.</summary>
    [ObservableProperty]
    public partial bool HasInGameName { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHero))]
    public partial Bitmap? Hero { get; private set; }

    public bool HasHero => Hero is not null;

    [ObservableProperty]
    public partial IReadOnlyList<ResourceRow> Resources { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResources))]
    public partial string ResourcesHeader { get; private set; } = "";

    public bool HasResources => ResourcesHeader.Length > 0;

    public string FileName => Item?.FileName ?? "";
    public string Tag => Item?.Tag ?? "";

    /// <summary>The emoji shown when there is no thumbnail (what the file is).</summary>
    public string Icon => Item is { } item ? ItemIcons.Of(item.File.Kind, item.DetectedKey, item.File.Problems) : "";
    public CategoryStyle Style => Item?.Style ?? CategoryStyle.For(Core.Classification.Category.Unknown);
    public string CategoryText => Item?.CategoryLabel ?? "";
    public string? SubcategoryText => Item?.SubcategoryLabel;
    public bool IsMixed => Item?.File.Classification.Hints.HasFlag(Core.Classification.ClassificationHints.Mixed) == true;

    /// <summary>The user put this file in a category ("Move to category…"): the pane says what was detected, with Reset.</summary>
    public bool IsAssigned => Item?.IsAssigned == true;

    public string CategoryHeader => IsAssigned ? "CATEGORY · YOU CHOSE THIS" : "CATEGORY · FROM PACKAGE CONTENTS";

    public string DetectedText => Item is null ? "" : $"Detected: {Item.DetectedLabel}";

    public string ResetCategoryText => Item is null ? "" : $"Reset to {Item.CategoryNames.Of(Item.DetectedKey)}";

    /// <summary>"Reset": back to what was detected.</summary>
    public event EventHandler<CategoryAssignRequest>? CategoryAssignRequested;

    [RelayCommand]
    private void ResetCategory()
    {
        if (Item is { IsAssigned: true } item)
        {
            CategoryAssignRequested?.Invoke(this, new CategoryAssignRequest([item.Id], null));
        }
    }

    public bool HasCreator => Item?.Creator is not null;
    public string CreatorName => Item?.Creator?.Name ?? "Unknown creator";
    public string CreatorInitials => Item?.Creator is { } c ? Labels.Initials(c.Name) : "?";
    public Color CreatorColor => Item?.Creator is { } c ? Labels.AvatarColor(c.Key) : Labels.UnknownCreatorColor;
    public string? ConfidenceText => Item?.Creator is { } c ? $"{c.Percent}%" : null;
    public bool IsMidConfidence => Item?.Creator is { Percent: < Labels.HighConfidencePercent };
    public string EvidenceText => Item?.Detected switch
    {
        { IsConfident: true } c => $"Detected from: {Labels.EvidenceList(c)}",
        { } maybe => $"Maybe {maybe.Name} ({maybe.Percent}%, from {Labels.EvidenceList(maybe)}): not sure enough to sort by.",
        null => "Nothing in the file name, folder or download source says who made it.",
    };

    public IReadOnlyList<string> Problems => Item is null ? [] : Labels.ProblemTexts(Item.File.Problems);
    public bool HasProblems => Problems.Count > 0;
    public bool IsDuplicate => Item?.IsDuplicate == true;
    public bool IsDisabled => Item?.IsDisabled == true;

    /// <summary>The action button: "Disable" for a file the game loads, "Enable" for one in Mods_Disabled.</summary>
    public string ToggleDisabledText => IsDisabled ? "Enable" : "Disable";

    /// <summary>Disable / Enable from the action bar.</summary>
    public event EventHandler<FileActionRequest>? ActionRequested;

    /// <summary>Unlock from the lock box.</summary>
    public event EventHandler<LockRequest>? LockRequested;

    public bool IsLocked => Item?.IsLocked == true;

    /// <summary>"Locked with its folder “My Hair Collection”: Organize won't move it."</summary>
    public string LockText => Item?.LockedWithFolder is { } folder
        ? $"Locked with its folder “{folder}”: Organize won't move it."
        : "Locked: Organize won't move it.";

    public string UnlockText => Item?.LockedWithFolder is not null ? "Unlock the folder" : "Unlock";

    /// <summary>The lock state changed without a new selection (a lock or unlock): only the lock box updates.</summary>
    public void RefreshLock()
    {
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(LockText));
        OnPropertyChanged(nameof(UnlockText));
    }

    /// <summary>A file locked with its folder unlocks the folder (the file has no lock of its own to remove).</summary>
    [RelayCommand]
    private void Unlock()
    {
        if (Item is not { IsLocked: true } item)
        {
            return;
        }

        LockRequested?.Invoke(this, item.LockedWithFolder is { } folder
            ? LockRequest.ForFolder(LockAction.UnlockFolder, folder)
            : new LockRequest(LockAction.UnlockFiles, [item.Id]));
    }

    public string PathText => Item?.RootRelativePath ?? "";
    public string SizeText => Item is null ? "" : Formatting.FileSize(Item.File.SizeBytes, CultureInfo.CurrentCulture);
    public string ModifiedText => Item is null ? "" : When(Item.File.LastWriteUtc);
    public string AddedText => Item is null ? "" : When(Item.File.FirstSeenUtc);

    [ObservableProperty]
    public partial string MultipleTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string MultipleSizeText { get; private set; } = "";

    /// <summary>Shows <paramref name="selection"/>. Returns immediately; the slow parts load in the background.</summary>
    public void Show(IReadOnlyList<LibraryItem> selection)
    {
        if (_loading is { } superseded)
        {
            // The old load may still hold the token, so the source is disposed only once that load has finished.
            superseded.Cancel();
            _ = Loading.ContinueWith(_ => superseded.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            _loading = null;
        }

        ReleaseHero();

        SelectedCount = selection.Count;
        Item = selection.Count == 1 ? selection[0] : null;
        Title = Item?.DisplayName ?? "";
        HasInGameName = false;
        Resources = [];
        ResourcesHeader = "";
        MultipleTitle = $"{selection.Count:N0} items selected";
        MultipleSizeText = Formatting.FileSize(selection.Sum(i => i.File.SizeBytes), CultureInfo.CurrentCulture) + " in total";
        OnPropertyChanged(string.Empty); // every derived property above reads Item

        if (Item is { } item)
        {
            _loading = new CancellationTokenSource();
            Loading = LoadAsync(item, _loading.Token);
        }
        else
        {
            Loading = Task.CompletedTask;
        }
    }

    [RelayCommand(CanExecute = nameof(IsSingle))]
    private void RevealInExplorer()
    {
        if (Item is { } item)
        {
            shell.RevealInExplorer(item.FullPath);
        }
    }

    /// <summary>
    /// Set while a batch runs ("Waiting for “Disabling” to finish"): the pane's file action waits and shows this
    /// as its tooltip, since only one batch runs at a time.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleDisabledCommand), nameof(TrashCommand))]
    [NotifyPropertyChangedFor(nameof(ToggleDisabledTip), nameof(TrashTip))]
    public partial string? WaitingFor { get; set; }

    public string ToggleDisabledTip => WaitingFor ?? "Disabled files move to Mods_Disabled, where the game doesn't load them.";

    private bool CanToggleDisabled() => IsSingle && WaitingFor is null;

    [RelayCommand(CanExecute = nameof(CanToggleDisabled))]
    private void ToggleDisabled()
    {
        if (Item is { } item)
        {
            ActionRequested?.Invoke(this, new FileActionRequest(item.IsDisabled ? FileAction.Enable : FileAction.Disable, [item]));
        }
    }

    public string TrashTip => WaitingFor ?? "Moves it to the app's trash. You can undo it, or restore it from History.";

    /// <summary>"Delete": to the app's trash, like the library's Delete key (undoable).</summary>
    [RelayCommand(CanExecute = nameof(CanToggleDisabled))]
    private void Trash()
    {
        if (Item is { } item)
        {
            ActionRequested?.Invoke(this, new FileActionRequest(FileAction.Trash, [item]));
        }
    }

    [RelayCommand(CanExecute = nameof(IsSingle))]
    private Task CopyPath() => Item is { } item ? shell.CopyTextAsync(item.FullPath) : Task.CompletedTask;

    public void Dispose()
    {
        _loading?.Cancel();
        ReleaseHero();
    }

    private async Task LoadAsync(LibraryItem item, CancellationToken ct)
    {
        try
        {
            // Index data first (fast), then the package itself (slower), then the big picture.
            var counts = await files.GetResourceTypeCountsAsync(item.Id, ct);
            ct.ThrowIfCancellationRequested();
            ShowResources(counts);

            if (item.IsReadablePackage)
            {
                var title = await ReadTitleAsync(item, ct);
                ct.ThrowIfCancellationRequested();
                if (title is not null)
                {
                    Title = title;
                    HasInGameName = true;
                }

                var hero = await thumbnails.AcquireAsync(item, HeroWidth, ct);
                if (ct.IsCancellationRequested)
                {
                    hero?.Dispose();
                    return;
                }

                _heroLease = hero;
                Hero = hero?.Bitmap;
            }
        }
        catch (OperationCanceledException)
        {
            // A newer selection took over.
        }
        catch (Exception e)
        {
            // The basics are already on screen; only the extras are missing.
            LogLoadFailed(logger, item.FullPath, e);
        }
    }

    private void ShowResources(IReadOnlyList<ResourceTypeCount> counts)
    {
        var total = counts.Sum(c => c.Count);
        ResourcesHeader = total == 0 ? "" : $"Package contents · {total:N0} resource{(total == 1 ? "" : "s")}";
        Resources = [.. counts.Select(c => new ResourceRow(Labels.ResourceTypeName(c.Type), Labels.Hex(c.Type), $"×{c.Count:N0}", DotColor(c.Type)))];
    }

    private async Task<string?> ReadTitleAsync(LibraryItem item, CancellationToken ct)
    {
        try
        {
            // Off the UI thread: opening the package is blocking IO.
            return await Task.Run(() => PackageDetailsReader.ReadTitleAsync(item.FullPath, ct), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogTitleFailed(logger, item.FullPath, e.Message);
            return null; // moved, locked or damaged since the scan: the file name will do
        }
    }

    private void ReleaseHero()
    {
        Hero = null; // stop showing it before giving it back
        _heroLease?.Dispose();
        _heroLease = null;
    }

    private string When(DateTime utc) => Formatting.When(utc, time.GetUtcNow(), time.LocalTimeZone, CultureInfo.CurrentCulture);

    private static Color DotColor(uint type) =>
        type == ResourceTypes.CasPart ? CategoryStyle.Swatch(Core.Classification.Category.CreateASim)
        : type is ResourceTypes.ObjectDefinition or ResourceTypes.ObjectCatalog ? CategoryStyle.Swatch(Core.Classification.Category.BuildBuy)
        : ResourceTypes.IsTuning(type) || type == ResourceTypes.StringTable ? CategoryStyle.Swatch(Core.Classification.Category.Tuning)
        : type == ResourceTypes.Clip ? CategoryStyle.Swatch(Core.Classification.Category.PoseAnimation)
        : Color.Parse("#94A3B8");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't load the details of {Path}")]
    private static partial void LogLoadFailed(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "No in-game name for {Path}: {Reason}")]
    private static partial void LogTitleFailed(ILogger logger, string path, string reason);
}
