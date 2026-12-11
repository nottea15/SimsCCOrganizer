using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Creators;

namespace SimsModManager.App.ViewModels;

/// <summary>A download-site chip in the creator review ("Patreon", "TSR", "Folder").</summary>
public sealed record SiteChip(string Name, Color Color);

/// <summary>
/// One creator in the review table: who, how many files, from where, how sure, samples, and the actions (Confirm,
/// Rename, the ⋯ menu). Opened, it lists its files to tick for "Move to…".
/// </summary>
public sealed partial class CreatorRowViewModel(CreatorSummary summary, CreatorReviewViewModel owner) : ViewModelBase
{
    /// <summary>An opened creator lists this many files; the filter finds the rest.</summary>
    public const int MaxShownFiles = 200;

    private IReadOnlyList<CreatorFileViewModel>? _files;
    private IReadOnlyList<CreatorFileViewModel> _matching = [];
    private CreatorFileViewModel? _anchor;

    public CreatorSummary Summary { get; private set; } = summary;
    public string Name => Summary.Name;
    public string Initials => Labels.Initials(Summary.Name);
    public Color AvatarColor => Labels.AvatarColor(Summary.Key);
    public string Basis => Summary.PossibleDuplicateOf is { } other ? $"possible duplicate of {other}" : Summary.Basis;
    public string FilesText => Summary.Files.Count.ToString("N0", CultureInfo.CurrentCulture);
    public IReadOnlyList<SiteChip> Sites { get; private set; } = MakeSites(summary);
    public IReadOnlyList<CreatorSample> Samples => Summary.Samples;

    public int Percent => Summary.Percent;
    public string PercentText => $"{Summary.Percent}%";

    /// <summary>The confidence bar's fill, 0–1 of the track.</summary>
    public double Fill => Summary.Confidence;
    public bool IsMid => Summary.Percent is >= 50 and < Labels.HighConfidencePercent;
    public bool IsLow => Summary.Percent < 50;

    public bool IsConfirmed => Summary.IsConfirmed;
    public string ConfirmText => IsConfirmed ? "✓ Confirmed" : "Confirm";
    public bool NeedsReview => Summary.NeedsReview;

    public bool CanMerge => Summary.PossibleDuplicateOf is not null;
    public string MergeText => $"Merge → {Summary.PossibleDuplicateOf}";

    /// <summary>"Not a creator" is offered only before confirming: a trusted creator can't vanish by one mis-click.</summary>
    public bool CanIgnore => !IsConfirmed;

    /// <summary>Only an unconfirmed creator has a tick box (to confirm several at once); a confirmed one says so on its button.</summary>
    public bool CanCheck => !IsConfirmed;

    /// <summary>Ticked, for "Confirm N" in the selection bar.</summary>
    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    /// <summary>Inline rename: the name cell turns into a text box.</summary>
    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    public partial string RenameText { get; set; } = "";

    /// <summary>The file list under the row is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilesText), nameof(OpenFiles))]
    public partial bool IsExpanded { get; set; }

    /// <summary>
    /// This row while its file list is open, else null. The list's controls are built from it, so a closed row
    /// builds none (a hidden list would still cost its controls on every row of the table).
    /// </summary>
    public CreatorRowViewModel? OpenFiles => IsExpanded ? this : null;

    public string ShowFilesText => IsExpanded ? "Hide files" : Summary.Files.Count == 1 ? "Show its file" : $"Show its {FilesText} files";

    [ObservableProperty]
    public partial string FileFilter { get; set; } = "";

    /// <summary>The opened list: the files matching the filter, at most <see cref="MaxShownFiles"/>.</summary>
    public IReadOnlyList<CreatorFileViewModel> VisibleFiles { get; private set; } = [];

    public string FilesInfoText { get; private set; } = "";
    public string MoreFilesText { get; private set; } = "";
    public bool HasMoreFiles => MoreFilesText.Length > 0;

    /// <summary>The header box: every matching file ticked (<see cref="AllOn"/>), some (<see cref="AllMixed"/>), or none.</summary>
    public bool AllOn { get; private set; }
    public bool AllMixed { get; private set; }

    partial void OnIsExpandedChanged(bool value)
    {
        owner.OnRowExpanded(this, value);
        if (value)
        {
            RefreshFiles();
        }
    }

    partial void OnFileFilterChanged(string value) => RefreshFiles();

    partial void OnIsCheckedChanged(bool value) => owner.OnCreatorChecked(this, value);

    [RelayCommand]
    private Task ToggleConfirmAsync() => owner.ToggleConfirmAsync(this);

    [RelayCommand]
    private void StartRename()
    {
        RenameText = Name;
        IsRenaming = true;
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;

    [RelayCommand]
    private async Task CommitRenameAsync()
    {
        IsRenaming = false;
        if (!string.IsNullOrWhiteSpace(RenameText) && RenameText.Trim() != Name)
        {
            await owner.MergeAsync(Name, RenameText.Trim());
        }
    }

    [RelayCommand]
    private Task MergeAsync() => Summary.PossibleDuplicateOf is { } into ? owner.MergeAsync(Name, into) : Task.CompletedTask;

    [RelayCommand]
    private void ToggleFiles() => IsExpanded = !IsExpanded;

    /// <summary>⋯ → Move files to…: opens the list with every file ticked, and the picker.</summary>
    [RelayCommand]
    private void MoveFiles() => owner.MoveAllFiles(this);

    [RelayCommand]
    private void MergeInto() => owner.OpenMerge(this);

    [RelayCommand]
    private Task NotACreatorAsync() => owner.IgnoreAsync(this);

    [RelayCommand]
    private void ClearFilter() => FileFilter = "";

    /// <summary>The header box: ticks every matching file (the hidden ones too), or unticks them all if all were ticked.</summary>
    [RelayCommand]
    private void ToggleAll() => owner.SetSelected(_matching, !AllOn);

    /// <summary>Shift-click: ticks the shown files from the last one clicked up to this one.</summary>
    internal void SelectRangeTo(CreatorFileViewModel file)
    {
        var from = _anchor is null ? -1 : IndexOf(VisibleFiles, _anchor);
        var to = IndexOf(VisibleFiles, file);
        if (from < 0 || to < 0)
        {
            file.IsSelected = !file.IsSelected;
            return;
        }

        owner.SetSelected([.. VisibleFiles.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1)], true);
        _anchor = file;
    }

    /// <summary>All the creator's files, made when the row first opens (a big creator has thousands).</summary>
    internal IReadOnlyList<CreatorFileViewModel> Files => _files ??= owner.MakeFiles(this);

    internal void OnFileToggled(CreatorFileViewModel file)
    {
        _anchor = file;
        RefreshAllState();
    }

    internal void RefreshAllState()
    {
        var on = _matching.Count(f => f.IsSelected);
        AllOn = on > 0 && on == _matching.Count;
        AllMixed = on > 0 && !AllOn;
        OnPropertyChanged(nameof(AllOn));
        OnPropertyChanged(nameof(AllMixed));
    }

    private void RefreshFiles()
    {
        var filter = FileFilter.Trim();
        _matching = filter.Length == 0
            ? Files
            : [.. Files.Where(f => f.FileName.Contains(filter, StringComparison.CurrentCultureIgnoreCase))];
        VisibleFiles = [.. _matching.Take(MaxShownFiles)];
        FilesInfoText = filter.Length == 0
            ? CreatorReviewViewModel.Plural(Files.Count, "file")
            : $"{_matching.Count.ToString("N0", CultureInfo.CurrentCulture)} of {CreatorReviewViewModel.Plural(Files.Count, "file")} match";
        MoreFilesText = _matching.Count > MaxShownFiles
            ? $"and {(_matching.Count - MaxShownFiles).ToString("N0", CultureInfo.CurrentCulture)} more: type in the filter to find them"
            : "";
        OnPropertyChanged(nameof(VisibleFiles));
        OnPropertyChanged(nameof(FilesInfoText));
        OnPropertyChanged(nameof(MoreFilesText));
        OnPropertyChanged(nameof(HasMoreFiles));
        RefreshAllState();
    }

    /// <summary>
    /// Takes this creator's summary from a fresh detection (after a correction), keeping the row itself: the review
    /// list then keeps the controls it shows for it. Bindings refresh only when something the row shows changed. The
    /// file list is always rebuilt, because a file's reason ("set by you") can change while the summary does not.
    /// </summary>
    internal void Update(CreatorSummary summary)
    {
        var changed = !SameContent(Summary, summary);
        Summary = summary;
        if (_files is not null)
        {
            _files = null;
            _anchor = null;
            if (IsExpanded)
            {
                RefreshFiles();
            }
        }

        if (changed)
        {
            Sites = MakeSites(summary);
            OnPropertyChanged(string.Empty); // every property reads from Summary
        }
    }

    private static bool SameContent(CreatorSummary a, CreatorSummary b) =>
        a.Name == b.Name && a.Key == b.Key && a.Confidence.Equals(b.Confidence) && a.BasisSignal == b.BasisSignal
        && a.Basis == b.Basis && a.IsConfirmed == b.IsConfirmed && a.PossibleDuplicateOf == b.PossibleDuplicateOf
        && a.Files.SequenceEqual(b.Files) && a.Sites.SequenceEqual(b.Sites) && a.Samples.SequenceEqual(b.Samples);

    private static IReadOnlyList<SiteChip> MakeSites(CreatorSummary summary) =>
        [.. summary.Sites.Select(s => new SiteChip(Labels.SiteName(s), Labels.SiteColor(s)))];

    private static int IndexOf(IReadOnlyList<CreatorFileViewModel> files, CreatorFileViewModel file)
    {
        for (var i = 0; i < files.Count; i++)
        {
            if (ReferenceEquals(files[i], file))
            {
                return i;
            }
        }

        return -1;
    }
}
