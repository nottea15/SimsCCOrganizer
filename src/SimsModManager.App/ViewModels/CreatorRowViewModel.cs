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
/// Rename, the ⋯ menu). A click on the row opens it: every one of its files is listed under it (as lines of the
/// table's own virtualized list), to tick for "Move to…" or "Move to Unknown".
/// </summary>
public sealed partial class CreatorRowViewModel : ViewModelBase
{
    /// <summary>A ticked creator under this confidence is highlighted, so it gets a look before "Confirm N".</summary>
    public const int UnsurePercent = 70;

    private readonly CreatorReviewViewModel _owner;
    private IReadOnlyList<CreatorFileViewModel>? _files;
    private IReadOnlyList<CreatorFileViewModel> _matching = [];
    private CreatorFileViewModel? _anchor;

    public CreatorRowViewModel(CreatorSummary summary, CreatorReviewViewModel owner)
    {
        _owner = owner;
        Summary = summary;
        Sites = MakeSites(summary);
        FilesHeader = new CreatorFilesHeader(this);
    }

    public CreatorSummary Summary { get; private set; }

    /// <summary>The line above the opened file list (filter box, tick-all box, "Hide files"): one object per row, so the list keeps its controls.</summary>
    public CreatorFilesHeader FilesHeader { get; }
    public string Name => Summary.Name;
    public string Initials => Labels.Initials(Summary.Name);
    public Color AvatarColor => Labels.AvatarColor(Summary.Key);
    public string Basis => Summary.PossibleDuplicateOf is { } other ? $"possible duplicate of {other}" : Summary.Basis;
    public string FilesText => Summary.Files.Count.ToString("N0", CultureInfo.CurrentCulture);
    public IReadOnlyList<SiteChip> Sites { get; private set; }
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
    [NotifyPropertyChangedFor(nameof(IsUnsureTicked))]
    public partial bool IsChecked { get; set; }

    /// <summary>Ticked but under <see cref="UnsurePercent"/>: the row turns amber so it gets a look before confirming.</summary>
    public bool IsUnsureTicked => IsChecked && Summary.Percent < UnsurePercent;

    /// <summary>The Unknown panel is widened: the table hides its Sources and Samples columns to make room.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    public partial bool IsCompact { get; set; }

    public bool ShowDetails => !IsCompact;

    /// <summary>Inline rename: the name cell turns into a text box.</summary>
    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    public partial string RenameText { get; set; } = "";

    /// <summary>The file list under the row is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilesText), nameof(Chevron))]
    public partial bool IsExpanded { get; set; }

    public string Chevron => IsExpanded ? "▾" : "▸";

    public string ShowFilesText => IsExpanded ? "Hide files" : Summary.Files.Count == 1 ? "Show its file" : $"Show its {FilesText} files";

    [ObservableProperty]
    public partial string FileFilter { get; set; } = "";

    /// <summary>The opened list: every file matching the filter (the table's list is virtualized, so thousands are fine).</summary>
    public IReadOnlyList<CreatorFileViewModel> VisibleFiles { get; private set; } = [];

    public string FilesInfoText { get; private set; } = "";

    /// <summary>The header box: every matching file ticked (<see cref="AllOn"/>), some (<see cref="AllMixed"/>), or none.</summary>
    public bool AllOn { get; private set; }
    public bool AllMixed { get; private set; }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            RefreshFiles();
        }

        _owner.OnRowExpanded(this, value);
    }

    partial void OnFileFilterChanged(string value) => RefreshFiles();

    partial void OnIsCheckedChanged(bool value) => _owner.OnCreatorChecked(this, value);

    [RelayCommand]
    private Task ToggleConfirmAsync() => _owner.ToggleConfirmAsync(this);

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
            await _owner.MergeAsync(Name, RenameText.Trim());
        }
    }

    [RelayCommand]
    private Task MergeAsync() => Summary.PossibleDuplicateOf is { } into ? _owner.MergeAsync(Name, into) : Task.CompletedTask;

    [RelayCommand]
    private void ToggleFiles() => IsExpanded = !IsExpanded;

    /// <summary>⋯ → Move files to…: opens the list with every file ticked, and the picker.</summary>
    [RelayCommand]
    private void MoveFiles() => _owner.MoveAllFiles(this);

    [RelayCommand]
    private void MergeInto() => _owner.OpenMerge(this);

    [RelayCommand]
    private Task NotACreatorAsync() => _owner.IgnoreAsync(this);

    [RelayCommand]
    private void ClearFilter() => FileFilter = "";

    /// <summary>The header box: ticks every matching file (the hidden ones too), or unticks them all if all were ticked.</summary>
    [RelayCommand]
    private void ToggleAll() => _owner.SetSelected(_matching, !AllOn);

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

        _owner.SetSelected([.. VisibleFiles.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1)], true);
        _anchor = file;
    }

    /// <summary>All the creator's files, made when the row first opens (a big creator has thousands).</summary>
    internal IReadOnlyList<CreatorFileViewModel> Files => _files ??= _owner.MakeFiles(this);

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
        VisibleFiles = _matching;
        FilesInfoText = filter.Length == 0
            ? CreatorReviewViewModel.Plural(Files.Count, "file")
            : $"{_matching.Count.ToString("N0", CultureInfo.CurrentCulture)} of {CreatorReviewViewModel.Plural(Files.Count, "file")} match";
        OnPropertyChanged(nameof(VisibleFiles));
        OnPropertyChanged(nameof(FilesInfoText));
        RefreshAllState();
        _owner.OnRowFilesChanged(this);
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
