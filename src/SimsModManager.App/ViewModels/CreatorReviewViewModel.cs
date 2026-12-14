using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;

namespace SimsModManager.App.ViewModels;

public enum CreatorFilter
{
    All,
    NeedsReview,
    Confirmed,
}

/// <summary>What the Unknown panel shows: its groups, its loose files, or the files of one group.</summary>
public enum UnknownPanelView
{
    Groups,
    LooseFiles,
    Group,
}

/// <summary>
/// The Organize wizard's "Review detected creators" step (Figma frame 03, row actions in design/creator-actions.html).
/// Detects creators over the library's files with the saved rules, shows one row per creator and the Unknown panel,
/// and saves each correction at once as a rule (they apply to every later load and scan, not only to this organize
/// run), then detects again. Corrections: Confirm (one, or ticked ones), Rename / Merge into, "Not a creator", files
/// moved with "Move to…" (an existing or a new creator) or "Move to Unknown", and groups of unknown files moved to a
/// creator (with a rule for later scans when one can claim them). The last one can be undone from the notice bar.
/// The words are the same everywhere: "Move to…" for files and groups, "Merge into…" for a whole creator, "ticked"
/// for what the selection bars act on, one picker for every choice of creator.
/// </summary>
public sealed partial class CreatorReviewViewModel(
    CreatorRepository creators, IReadOnlyList<IndexedFile> files, TimeProvider time, ILogger logger, CategoryLabels? names = null) : ViewModelBase
{
    /// <summary>The library's category names, for the file tags.</summary>
    internal CategoryLabels Names { get; } = names ?? CategoryLabels.Default;

    /// <summary>Opening or closing a creator with more files than this replaces the table's list instead of updating it.</summary>
    private const int ResetLinesAbove = 300;

    private const string MoveNote = "One-off: only these files, remembered by file name, so they stay put after rescans and moves.";
    private const string GroupNote = "Without a rule, only the files in the group now are moved.";

    private IReadOnlyList<CreatorRowViewModel> _allRows = [];
    private List<ReviewFile> _reviewFiles = [];
    private IReadOnlyList<string> _knownCreators = [];

    // The selection and opened rows are kept by file index and creator key, so they survive the reload after each save.
    private readonly HashSet<int> _selected = [];
    /// <summary>Files with no creator (the Unknown panel's): ticked there, they belong to the panel's bar, not the table's.</summary>
    private HashSet<int> _unknown = [];
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly HashSet<string> _checked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _checkedClusters = new(StringComparer.Ordinal);
    private Dictionary<string, List<int>> _byFolder = [];
    private bool _selecting;
    /// <summary>File names the user sent to Unknown (from the rule set): their loose line offers Reset.</summary>
    private HashSet<string> _unknownByYou = new(StringComparer.OrdinalIgnoreCase);

    private bool _building;
    private Func<Task>? _undo;

    private readonly ObservableCollection<CreatorRowViewModel> _rows = [];

    /// <summary>The rows shown (filtered and sorted). Updated in place, so rows that stay keep their controls.</summary>
    public IReadOnlyList<CreatorRowViewModel> Rows => _rows;

    /// <summary>
    /// What the table's virtualized list shows: each creator row and, under an opened one, its
    /// <see cref="CreatorFilesHeader"/> and every file. One flat list, so a creator with thousands of files only
    /// builds controls for the lines on screen.
    /// </summary>
    [ObservableProperty]
    public partial ObservableCollection<object> Lines { get; private set; } = [];

    public IReadOnlyList<UnknownClusterViewModel> Clusters { get; private set; } = [];

    /// <summary>Every unknown file no group took (all of them: the panel's list is virtualized).</summary>
    public IReadOnlyList<CreatorFileViewModel> LooseFiles { get; private set; } = [];

    /// <summary>The "Not creators" chips at the bottom of the Unknown panel.</summary>
    public IReadOnlyList<IgnoredName> IgnoredNames { get; private set; } = [];
    public bool HasIgnoredNames => IgnoredNames.Count > 0;

    /// <summary>True once something was saved: the library must detect again when the wizard closes.</summary>
    public bool Changed { get; private set; }

    /// <summary>Saving a correction and detecting again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking), nameof(LoaderText))]
    public partial bool IsBusy { get; private set; }

    /// <summary>The first detection, right after the wizard opens: the table is still empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking), nameof(LoaderText))]
    public partial bool IsLoading { get; private set; } = true;

    /// <summary>Loading or saving: the loader shows over the table and the panel, and takes the clicks.</summary>
    public bool IsWorking => IsLoading || IsBusy;

    public string LoaderText => IsLoading ? $"Looking for creators in {Plural(files.Count, "file")}…" : "Updating creators…";

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>What the last correction did ("Moved 3 files to Bella."), with Undo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; private set; }

    public bool HasNotice => Notice is not null;

    /// <summary>The open "Move to…" / "Merge into…" picker, if any.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPickerOpen))]
    public partial CreatorPickerViewModel? Picker { get; private set; }

    public bool IsPickerOpen => Picker is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectionText))]
    [NotifyCanExecuteChangedFor(nameof(MoveSelectedCommand))]
    public partial int SelectedCount { get; private set; }

    public bool HasSelection => SelectedCount > 0;
    public string SelectionText => SelectedCount == 1 ? "1 file ticked" : $"{SelectedCount.ToString("N0", CultureInfo.CurrentCulture)} files ticked";

    /// <summary>Ticked files in the Unknown panel's list: the panel's own "Move to…" bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLooseSelection), nameof(LooseSelectionText))]
    [NotifyCanExecuteChangedFor(nameof(MoveSelectedLooseCommand))]
    public partial int SelectedLooseCount { get; private set; }

    public bool HasLooseSelection => SelectedLooseCount > 0;
    public string LooseSelectionText => $"{SelectedLooseCount.ToString("N0", CultureInfo.CurrentCulture)} ticked";

    /// <summary>Ticked creators (hidden by the filter too): the "Confirm N" bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckedCreators), nameof(CheckedText), nameof(ConfirmCheckedText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCheckedCommand))]
    public partial int CheckedCount { get; private set; }

    public bool HasCheckedCreators => CheckedCount > 0;
    public string CheckedText => CheckedCount == 1 ? "1 creator ticked" : $"{CheckedCount.ToString("N0", CultureInfo.CurrentCulture)} creators ticked";
    public string ConfirmCheckedText => $"✓ Confirm {CheckedCount.ToString("N0", CultureInfo.CurrentCulture)}";

    /// <summary>"1 is under 70% sure": ticked creators the selection bar asks to check before confirming.</summary>
    [ObservableProperty]
    public partial string CheckedUnsureText { get; private set; } = "";

    /// <summary>"Tick ≥ 85% (N)": unconfirmed creators that sure, not ticked yet.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TickSureCommand))]
    public partial int SureCount { get; private set; }

    public string TickSureText => $"Tick ≥ {Labels.HighConfidencePercent}% ({SureCount.ToString("N0", CultureInfo.CurrentCulture)})";

    partial void OnSureCountChanged(int value) => OnPropertyChanged(nameof(TickSureText));

    // ----- The Unknown panel -----

    /// <summary>The panel takes most of the width (the table hides its Sources and Samples columns).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WidenText))]
    public partial bool IsUnknownWide { get; private set; }

    public string WidenText => IsUnknownWide ? "Narrow" : "Widen";

    partial void OnIsUnknownWideChanged(bool value)
    {
        foreach (var row in _allRows)
        {
            row.IsCompact = value;
        }
    }

    [RelayCommand]
    private void ToggleUnknownWide() => IsUnknownWide = !IsUnknownWide;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroupsView), nameof(IsLooseView), nameof(IsGroupView), nameof(IsFilesView))]
    public partial UnknownPanelView PanelView { get; private set; }

    public bool IsGroupsView => PanelView == UnknownPanelView.Groups;
    public bool IsLooseView => PanelView == UnknownPanelView.LooseFiles;
    public bool IsGroupView => PanelView == UnknownPanelView.Group;
    public bool IsFilesView => PanelView != UnknownPanelView.Groups;

    /// <summary>The group whose files the panel shows (<see cref="UnknownPanelView.Group"/>).</summary>
    [ObservableProperty]
    public partial UnknownClusterViewModel? OpenedCluster { get; private set; }

    /// <summary>The files the panel lists: its loose files, or the opened group's.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CreatorFileViewModel> PanelFiles { get; private set; } = [];

    [ObservableProperty]
    public partial string GroupsTabText { get; private set; } = "Groups";

    [ObservableProperty]
    public partial string LooseTabText { get; private set; } = "Loose files";

    /// <summary>"Unknown creator · 812 files".</summary>
    [ObservableProperty]
    public partial string UnknownHeader { get; private set; } = "Unknown creator";

    /// <summary>The share of the library's files that have a creator: the panel's progress bar.</summary>
    [ObservableProperty]
    public partial double SortedFill { get; private set; }

    [ObservableProperty]
    public partial string SortedText { get; private set; } = "";

    /// <summary>No unknown file is left: the panel says so instead of listing nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnknown))]
    public partial bool IsAllSorted { get; private set; }

    public bool HasUnknown => !IsAllSorted;

    [RelayCommand]
    private void ShowGroups()
    {
        OpenedCluster = null;
        PanelView = UnknownPanelView.Groups;
        PanelFiles = [];
    }

    [RelayCommand]
    private void ShowLooseFiles()
    {
        OpenedCluster = null;
        PanelView = UnknownPanelView.LooseFiles;
        PanelFiles = LooseFiles;
        UpdateSelectionCounts();
    }

    internal void OpenCluster(UnknownClusterViewModel cluster)
    {
        OpenedCluster = cluster;
        PanelView = UnknownPanelView.Group;
        PanelFiles = MakeClusterFiles(cluster);
        UpdateSelectionCounts();
    }

    /// <summary>Ticked groups: the panel's "Move N groups" bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckedClusters))]
    [NotifyCanExecuteChangedFor(nameof(MoveCheckedClustersCommand), nameof(MoveCheckedClustersToSuggestionsCommand))]
    public partial int CheckedClusterCount { get; private set; }

    public bool HasCheckedClusters => CheckedClusterCount > 0;

    [ObservableProperty]
    public partial string CheckedClustersText { get; private set; } = "";

    /// <summary>Every ticked group has a suggestion: "Move to suggested" can move them all.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCheckedClustersToSuggestionsCommand))]
    public partial bool CheckedClustersAllSuggested { get; private set; }

    /// <summary>"Tick ≥ 85% (N)" for groups: those with a sure suggestion, not ticked yet.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TickSureClustersCommand))]
    public partial int SureClusterCount { get; private set; }

    public string TickSureClustersText => $"Tick ≥ {Labels.HighConfidencePercent}% ({SureClusterCount.ToString("N0", CultureInfo.CurrentCulture)})";

    partial void OnSureClusterCountChanged(int value) => OnPropertyChanged(nameof(TickSureClustersText));

    /// <summary>The table header's box: every unconfirmed creator shown is ticked, some are, or none.</summary>
    [ObservableProperty]
    public partial bool AllCreatorsOn { get; private set; }

    [ObservableProperty]
    public partial bool AllCreatorsMixed { get; private set; }

    /// <summary>Any unconfirmed creator shown: otherwise the header box has nothing to tick.</summary>
    [ObservableProperty]
    public partial bool HasCheckableRows { get; private set; }

    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "Looking for creators…";

    [ObservableProperty]
    public partial string FooterText { get; private set; } = "";

    [ObservableProperty]
    public partial string AllText { get; private set; } = "All";

    [ObservableProperty]
    public partial string NeedsReviewText { get; private set; } = "To review";

    [ObservableProperty]
    public partial string ConfirmedText { get; private set; } = "Confirmed";

    [ObservableProperty]
    public partial string UnknownTitle { get; private set; } = "Unknown creator";


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsNeedsReview), nameof(IsConfirmedFilter))]
    public partial CreatorFilter Filter { get; set; }

    public bool IsAll => Filter == CreatorFilter.All;
    public bool IsNeedsReview => Filter == CreatorFilter.NeedsReview;
    public bool IsConfirmedFilter => Filter == CreatorFilter.Confirmed;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortText))]
    public partial CreatorSort Sort { get; set; }

    public string SortText => "Sort: " + Sort switch
    {
        CreatorSort.LeastSure => "Least sure first",
        CreatorSort.MostSure => "Most sure first",
        CreatorSort.Name => "Name",
        _ => "Most files",
    };

    partial void OnFilterChanged(CreatorFilter value) => ApplyView();

    partial void OnSearchTextChanged(string value) => ApplyView();

    partial void OnSortChanged(CreatorSort value) => ApplyView();

    [RelayCommand]
    private void ShowAll() => Filter = CreatorFilter.All;

    [RelayCommand]
    private void ShowNeedsReview() => Filter = CreatorFilter.NeedsReview;

    [RelayCommand]
    private void ShowConfirmed() => Filter = CreatorFilter.Confirmed;

    [RelayCommand]
    private void SetSort(CreatorSort sort) => Sort = sort;

    /// <summary>Detects with the saved rules and rebuilds the screen. Safe to call again after each change.</summary>
    public async Task LoadAsync()
    {
        try
        {
            await DetectAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task DetectAsync()
    {
        var rules = await creators.GetRuleSetAsync();
        _unknownByYou = rules.UnknownFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (review, reviewFiles) = await Task.Run(() =>
        {
            var matches = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(f.RelativePath, f.Zone))], rules);
            var reviewFiles = files.Select((f, i) => new ReviewFile(f.RelativePath, f.Zone, matches[i], f.Classification)).ToList();
            return (CreatorReview.Summarize(reviewFiles, rules.KnownCreators), reviewFiles);
        });

        _reviewFiles = reviewFiles;
        _knownCreators = rules.KnownCreators;
        _unknown = [.. review.LooseFiles, .. review.Clusters.SelectMany(c => c.Files)];
        _byFolder = Enumerable.Range(0, reviewFiles.Count)
            .GroupBy(i => FolderOf(reviewFiles[i].RelativePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        _checked.IntersectWith(review.Creators.Where(c => !c.IsConfirmed).Select(c => c.Key)); // confirmed ones lose their tick
        _selecting = true; // building rows and files restores their ticks; count once at the end
        _building = true; // opened rows list their files; the table's lines are built once, at the end
        try
        {
            // A creator that is still there keeps its row (and the controls showing it); only new creators get rows.
            var previous = new Dictionary<string, CreatorRowViewModel>(StringComparer.Ordinal);
            foreach (var row in _allRows)
            {
                previous.TryAdd(row.Summary.Key, row);
            }

            _allRows = [.. review.Creators.Select(c =>
            {
                if (previous.Remove(c.Key, out var row))
                {
                    row.Update(c);
                }
                else
                {
                    row = new CreatorRowViewModel(c, this) { IsCompact = IsUnknownWide, IsExpanded = _expanded.Contains(c.Key) };
                }

                row.IsChecked = _checked.Contains(c.Key);
                return row;
            })];
            LooseFiles = [.. review.LooseFiles.Select(i => MakeFile(i, row: null))];

            var opened = OpenedCluster?.Label;
            _checkedClusters.IntersectWith(review.Clusters.Select(c => c.Label));
            Clusters = [.. review.Clusters.Select(c => new UnknownClusterViewModel(c, this) { IsChecked = _checkedClusters.Contains(c.Label) })];
            OpenedCluster = Clusters.FirstOrDefault(c => c.Label == opened);
            if (PanelView == UnknownPanelView.Group && OpenedCluster is null)
            {
                PanelView = UnknownPanelView.Groups; // the group is gone: moved, or claimed by a rule
            }

            PanelFiles = PanelView switch
            {
                UnknownPanelView.LooseFiles => LooseFiles,
                UnknownPanelView.Group when OpenedCluster is { } cluster => MakeClusterFiles(cluster),
                _ => [],
            };
        }
        finally
        {
            _selecting = false;
            _building = false;
        }

        IgnoredNames = [.. rules.NotCreators.Select(n => new IgnoredName(n, new AsyncRelayCommand(() => RestoreNameAsync(n))))];
        OnPropertyChanged(nameof(Clusters));
        OnPropertyChanged(nameof(LooseFiles));
        OnPropertyChanged(nameof(IgnoredNames));
        OnPropertyChanged(nameof(HasIgnoredNames));

        var confirmed = _allRows.Count(r => r.IsConfirmed);
        var needsReview = _allRows.Count(r => r.NeedsReview);
        AllText = $"All {_allRows.Count:N0}";
        NeedsReviewText = $"To review {needsReview:N0}";
        ConfirmedText = $"Confirmed {confirmed:N0}";
        Subtitle = $"{Plural(_allRows.Count, "creator")} found · {needsReview:N0} need a look · corrections become reusable rules";
        UnknownTitle = $"Unknown creator – {Plural(review.UnknownFiles, "file")}";
        UnknownHeader = $"Unknown creator · {Plural(review.UnknownFiles, "file")}";
        GroupsTabText = $"Groups {Clusters.Count:N0}";
        LooseTabText = $"Loose files {LooseFiles.Count:N0}";
        SortedFill = files.Count == 0 ? 1 : 1 - (double)review.UnknownFiles / files.Count;
        SortedText = $"{(int)Math.Floor(SortedFill * 100)}% sorted";
        IsAllSorted = review.UnknownFiles == 0;
        FooterText = $"{confirmed:N0} confirmed · {_allRows.Count - confirmed:N0} pending · {review.UnknownFiles:N0} unknown → _Unknown Creator";
        ApplyView();
        UpdateSelectionCounts();
        UpdateClusterChecks();
    }

    /// <summary>"Tick ≥ 85%": ticks every unconfirmed creator that sure (the filter's hidden ones too); "Confirm N" then confirms them.</summary>
    [RelayCommand(CanExecute = nameof(HasSure))]
    private void TickSure()
    {
        _selecting = true;
        try
        {
            foreach (var row in _allRows.Where(r => r.CanCheck && r.Summary.Confidence >= CreatorSummary.HighConfidence))
            {
                row.IsChecked = true;
            }
        }
        finally
        {
            _selecting = false;
        }

        UpdateCreatorChecks();
    }

    private bool HasSure() => SureCount > 0;

    /// <summary>The selection bar's "Confirm N": every ticked creator, the ones the filter hides too.</summary>
    [RelayCommand(CanExecute = nameof(HasCheckedCreators))]
    private Task ConfirmCheckedAsync() =>
        ConfirmManyAsync([.. _allRows.Where(r => _checked.Contains(r.Summary.Key)).Select(r => r.Name)]);

    private async Task ConfirmManyAsync(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return;
        }

        if (await TrySaveAsync(async () =>
        {
            await creators.ConfirmAsync(names, Now);
            _checked.Clear(); // confirmed now, so nothing is left to tick
        }))
        {
            SetNotice(names.Count == 1 ? $"Confirmed {names[0]}." : $"Confirmed {Plural(names.Count, "creator")}.",
                () => creators.UnconfirmAsync(names));
        }
    }

    internal void OnCreatorChecked(CreatorRowViewModel row, bool isChecked)
    {
        if (isChecked && row.CanCheck)
        {
            _checked.Add(row.Summary.Key);
        }
        else
        {
            _checked.Remove(row.Summary.Key);
        }

        if (!_selecting)
        {
            UpdateCreatorChecks();
        }
    }

    /// <summary>The header box: ticks every unconfirmed creator shown, or unticks them all if all were ticked.</summary>
    [RelayCommand]
    private void ToggleAllCreators()
    {
        var on = !AllCreatorsOn;
        _selecting = true;
        try
        {
            foreach (var row in Rows.Where(r => r.CanCheck))
            {
                row.IsChecked = on;
            }
        }
        finally
        {
            _selecting = false;
        }

        UpdateCreatorChecks();
    }

    [RelayCommand]
    private void ClearChecked()
    {
        _selecting = true;
        try
        {
            foreach (var row in _allRows)
            {
                row.IsChecked = false;
            }
        }
        finally
        {
            _selecting = false;
        }

        _checked.Clear();
        UpdateCreatorChecks();
    }

    private void UpdateCreatorChecks()
    {
        CheckedCount = _checked.Count;
        var unsure = _allRows.Count(r => r.IsUnsureTicked);
        CheckedUnsureText = unsure switch
        {
            0 => "",
            1 => $"1 is under {CreatorRowViewModel.UnsurePercent}% sure: check it first",
            _ => $"{unsure:N0} are under {CreatorRowViewModel.UnsurePercent}% sure: check them first",
        };
        SureCount = _allRows.Count(r => r.CanCheck && !r.IsChecked && r.Summary.Confidence >= CreatorSummary.HighConfidence);
        var checkable = Rows.Where(r => r.CanCheck).ToList();
        HasCheckableRows = checkable.Count > 0;
        AllCreatorsOn = HasCheckableRows && checkable.All(r => r.IsChecked);
        AllCreatorsMixed = !AllCreatorsOn && checkable.Any(r => r.IsChecked);
    }

    internal Task ToggleConfirmAsync(CreatorRowViewModel row) => SaveAsync(async () =>
    {
        if (!row.IsConfirmed)
        {
            await creators.ConfirmAsync([row.Name], Now);
        }
        else if (!await creators.UnconfirmAsync(row.Name))
        {
            Error = $"{row.Name} has rules or files you moved to it, so it stays confirmed. Rules can be edited in Settings later.";
        }
    });

    internal Task MergeAsync(string from, string into) => SaveAsync(() => creators.MergeAsync(from, into, Now));

    // ----- Groups of unknown files -----

    internal void OnClusterChecked(UnknownClusterViewModel cluster, bool isChecked)
    {
        if (isChecked)
        {
            _checkedClusters.Add(cluster.Label);
        }
        else
        {
            _checkedClusters.Remove(cluster.Label);
        }

        if (!_selecting)
        {
            UpdateClusterChecks();
        }
    }

    private void UpdateClusterChecks()
    {
        var ticked = Clusters.Where(c => c.IsChecked).ToList();
        CheckedClusterCount = ticked.Count;
        CheckedClustersText = ticked.Count == 0 ? ""
            : $"{Plural(ticked.Count, "group")} ticked · {Plural(ticked.Sum(c => c.Cluster.Files.Count), "file")}";
        CheckedClustersAllSuggested = ticked.Count > 0 && ticked.All(c => c.HasSuggestion);
        SureClusterCount = Clusters.Count(c => c.IsSure && !c.IsChecked);
    }

    [RelayCommand(CanExecute = nameof(HasSureClusters))]
    private void TickSureClusters()
    {
        _selecting = true;
        try
        {
            foreach (var cluster in Clusters.Where(c => c.IsSure))
            {
                cluster.IsChecked = true;
            }
        }
        finally
        {
            _selecting = false;
        }

        UpdateClusterChecks();
    }

    private bool HasSureClusters() => SureClusterCount > 0;

    [RelayCommand(CanExecute = nameof(HasCheckedClusters))]
    private void MoveCheckedClusters() => OpenMoveClusters([.. Clusters.Where(c => c.IsChecked)]);

    /// <summary>Each ticked group to its own suggestion, with a rule where one can claim it.</summary>
    [RelayCommand(CanExecute = nameof(CheckedClustersAllSuggested))]
    private Task MoveCheckedClustersToSuggestionsAsync() =>
        MoveClustersAsync([.. Clusters.Where(c => c.IsChecked)], creator: null, makeRule: true);

    /// <summary>The picker for one group or the ticked ones, with "Make a rule" when a rule can claim them.</summary>
    internal void OpenMoveClusters(IReadOnlyList<UnknownClusterViewModel> clusters)
    {
        if (clusters.Count == 0)
        {
            return;
        }

        var fileCount = clusters.Sum(c => c.Cluster.Files.Count);
        var title = clusters.Count == 1
            ? $"Move group {clusters[0].Label} ({Plural(fileCount, "file")}) to"
            : $"Move {Plural(clusters.Count, "group")} ({Plural(fileCount, "file")}) to";
        var suggested = clusters.Select(c => c.Cluster.Suggestion).Distinct(StringComparer.Ordinal).ToList() is [{ } one] ? one : null;
        var ruleText = clusters.Count == 1
            ? (clusters[0].CanMakeRule ? clusters[0].RuleText : null)
            : clusters.Any(c => c.CanMakeRule) ? "Make rules for the groups a rule can claim, so later scans follow" : null;
        CreatorPickerViewModel? picker = null;
        picker = MakePicker(title, ruleText is null ? MoveNote : GroupNote, exceptKey: null,
            creator => MoveClustersAsync(clusters, creator, picker?.MakeRule == true),
            new PickerContext(suggested, suggested is null ? null : "suggested", Nearby(clusters.SelectMany(c => c.Cluster.Files), exceptKey: null)),
            toUnknown: null, ruleText);
        Picker = picker;
    }

    /// <summary>
    /// Moves groups of unknown files to a creator (<paramref name="creator"/>; null: each to its own suggestion). With
    /// <paramref name="makeRule"/>, a group a rule can claim gets the rule (later downloads follow); the rest are
    /// moved by file name. One save, one notice, one Undo.
    /// </summary>
    internal async Task MoveClustersAsync(IReadOnlyList<UnknownClusterViewModel> clusters, string? creator, bool makeRule)
    {
        Picker = null;
        var moved = clusters.Where(c => (creator ?? c.Cluster.Suggestion) is not null).ToList();
        if (moved.Count == 0)
        {
            return;
        }

        // One Core call, one transaction: a failure halfway leaves nothing half-saved and nothing to undo.
        var moves = moved.Select(cluster =>
        {
            var target = (creator ?? cluster.Cluster.Suggestion)!.Trim(); // filtered above
            var names = cluster.Cluster.Files.Select(i => FileName(_reviewFiles[i].RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return makeRule && cluster.Cluster is { RuleKind: { } kind, RulePattern: { } pattern }
                ? new GroupMove(target, names, kind, pattern)
                : new GroupMove(target, names);
        }).ToList();
        GroupMoveResult? result = null;
        if (!await TrySaveAsync(async () =>
        {
            result = await creators.MoveGroupsAsync(moves, Now);
            _checkedClusters.Clear();
        }) || result is not { } done)
        {
            return;
        }

        var ruled = moves.Count(m => m.RuleKind is not null);
        var files = moved.Sum(c => c.Cluster.Files.Count);
        var what = moved.Count == 1 ? $"group {moved[0].Label} ({Plural(files, "file")})" : $"{Plural(moved.Count, "group")} ({Plural(files, "file")})";
        var to = creator is not null ? $" to {creator.Trim()}" : moved.Count == 1 ? $" to {moved[0].Cluster.Suggestion}" : " to their suggested creators";
        var rules = ruled switch
        {
            0 => "",
            1 => " · rule saved for later scans",
            _ => $" · {ruled:N0} rules saved for later scans",
        };
        SetNotice($"Moved {what}{to}{rules}.", () => creators.UndoGroupsAsync(done, Now));
    }

    private IReadOnlyList<CreatorFileViewModel> MakeClusterFiles(UnknownClusterViewModel cluster)
    {
        var wasSelecting = _selecting;
        _selecting = true;
        try
        {
            return [.. cluster.Cluster.Files.OrderBy(i => FileName(_reviewFiles[i].RelativePath), StringComparer.CurrentCultureIgnoreCase).Select(i => MakeFile(i, row: null))];
        }
        finally
        {
            _selecting = wasSelecting;
        }
    }

    /// <summary>
    /// Creators that already have files in the same folders as these files, most files first: the picker's
    /// "Already in this folder" (a group of unknown files is often a creator's next download, saved next to the last).
    /// </summary>
    private List<(string Name, int Files)> Nearby(IEnumerable<int> indices, string? exceptKey)
    {
        var mine = indices.ToHashSet();
        return [.. mine
            .Select(i => FolderOf(_reviewFiles[i].RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(folder => _byFolder.GetValueOrDefault(folder) ?? [])
            .Where(i => !mine.Contains(i) && _reviewFiles[i].Match is { IsConfident: true })
            .GroupBy(i => _reviewFiles[i].Match!.Key, StringComparer.Ordinal) // Where above: Match is non-null
            .Where(g => g.Key != exceptKey)
            .OrderByDescending(g => g.Count())
            .Take(CreatorPickerViewModel.MaxNearby)
            .Select(g => (_allRows.FirstOrDefault(r => r.Summary.Key == g.Key)?.Name ?? _reviewFiles[g.First()].Match!.Name, g.Count()))];
    }

    // ----- Not a creator -----

    /// <summary>⋯ → Not a creator: the name is forgotten; its files fall back to their next clue or to Unknown.</summary>
    internal async Task IgnoreAsync(CreatorRowViewModel row)
    {
        var name = row.Name;
        var members = row.Summary.Files;
        var ignored = false;
        if (!await TrySaveAsync(async () => ignored = await creators.IgnoreAsync(name, Now)))
        {
            return;
        }

        if (!ignored)
        {
            Error = $"{name} is confirmed, so it stays. Unconfirm it first.";
            return;
        }

        var matched = members.Count(i => _reviewFiles[i].Match is { IsConfident: true });
        SetNotice($"“{name}” is no longer treated as a creator. {Outcome(members.Count, matched)}", () => creators.RestoreAsync(name));
    }

    private Task RestoreNameAsync(string name) => SaveAsync(() => creators.RestoreAsync(name));

    private static string Outcome(int files, int matched)
    {
        var its = files == 1 ? "Its file" : $"Its {Plural(files, "file")}";
        return matched == 0 ? $"{its} {(files == 1 ? "is" : "are")} now unknown."
            : matched == files ? $"{its} matched {(files == 1 ? "another creator" : "other creators")}."
            : $"{its}: {matched:N0} matched another creator, {files - matched:N0} {(files - matched == 1 ? "is" : "are")} now unknown.";
    }

    // ----- Selection and Move to… -----

    /// <summary>Makes the ticked-file view models for a row's files; ticks restored from the selection.</summary>
    internal IReadOnlyList<CreatorFileViewModel> MakeFiles(CreatorRowViewModel row)
    {
        var wasSelecting = _selecting;
        _selecting = true;
        try
        {
            return [.. row.Summary.Files.OrderBy(i => FileName(_reviewFiles[i].RelativePath), StringComparer.CurrentCultureIgnoreCase).Select(i => MakeFile(i, row))];
        }
        finally
        {
            _selecting = wasSelecting;
        }
    }

    private CreatorFileViewModel MakeFile(int index, CreatorRowViewModel? row)
    {
        var file = _reviewFiles[index];
        var match = file.Match;
        // Assigned by "Move to…", or sent to Unknown by the user: either way Reset hands it back to the detector.
        var setByYou = match is null
            ? _unknownByYou.Contains(FileName(file.RelativePath))
            : match.Evidence.Any(e => e.Signal == CreatorSignal.Assigned);
        return new CreatorFileViewModel(index, FileName(file.RelativePath), Names.Tag(file.Classification), FolderOf(file.RelativePath),
            match is null || setByYou ? "" : Labels.EvidenceList(match), setByYou, row, this)
        {
            IsSelected = _selected.Contains(index),
        };
    }

    internal void OnRowExpanded(CreatorRowViewModel row, bool expanded)
    {
        if (expanded)
        {
            _expanded.Add(row.Summary.Key);
        }
        else
        {
            _expanded.Remove(row.Summary.Key);
        }

        RebuildLines();
    }

    /// <summary>An opened row's file list changed (its filter, or a new detection): the table's lines follow.</summary>
    internal void OnRowFilesChanged(CreatorRowViewModel row)
    {
        if (row.IsExpanded)
        {
            RebuildLines();
        }
    }

    private void RebuildLines()
    {
        if (_building)
        {
            return;
        }

        var lines = new List<object>(_rows.Count);
        foreach (var row in _rows)
        {
            lines.Add(row);
            if (row.IsExpanded)
            {
                lines.Add(row.FilesHeader);
                lines.AddRange(row.VisibleFiles);
            }
        }

        // Opening a big creator adds thousands of lines: one reset is far cheaper than thousands of inserts.
        if (Math.Abs(lines.Count - Lines.Count) > ResetLinesAbove)
        {
            Lines = new ObservableCollection<object>(lines);
        }
        else
        {
            Lines.SyncTo(lines);
        }
    }

    internal void OnFileSelected(CreatorFileViewModel file, bool selected)
    {
        if (selected)
        {
            _selected.Add(file.Index);
        }
        else
        {
            _selected.Remove(file.Index);
        }

        if (!_selecting)
        {
            file.Row?.OnFileToggled(file);
            UpdateSelectionCounts();
        }
    }

    /// <summary>Ticks or unticks many files at once (a row's header box, Shift-click), counting once.</summary>
    internal void SetSelected(IReadOnlyList<CreatorFileViewModel> targets, bool selected)
    {
        _selecting = true;
        try
        {
            foreach (var file in targets)
            {
                file.IsSelected = selected;
            }
        }
        finally
        {
            _selecting = false;
        }

        foreach (var row in targets.Select(f => f.Row).OfType<CreatorRowViewModel>().Distinct())
        {
            row.RefreshAllState();
        }

        UpdateSelectionCounts();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        SetSelected([.. _allRows.Where(r => r.IsExpanded).SelectMany(r => r.Files).Concat(LooseFiles).Concat(PanelFiles).Where(f => f.IsSelected)], false);
        _selected.Clear(); // files of closed rows too
        UpdateSelectionCounts();
    }

    [RelayCommand]
    private void ClearCheckedClusters()
    {
        _selecting = true;
        try
        {
            foreach (var cluster in Clusters)
            {
                cluster.IsChecked = false;
            }
        }
        finally
        {
            _selecting = false;
        }

        _checkedClusters.Clear();
        UpdateClusterChecks();
    }

    /// <summary>Escape: closes the picker, or else clears every tick (files, creators, groups).</summary>
    [RelayCommand]
    private void Escape()
    {
        if (Picker is not null)
        {
            Picker = null;
        }
        else
        {
            ClearSelection();
            ClearChecked();
            ClearCheckedClusters();
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveSelected() => OpenMoveFiles([.. TickedInTable()]);

    /// <summary>The Unknown panel's own "Move to…": only the files ticked in the panel's list, as its bar counts them.</summary>
    [RelayCommand(CanExecute = nameof(HasLooseSelection))]
    private void MoveSelectedLoose() => OpenMoveFiles([.. PanelFiles.Where(f => f.IsSelected).Select(f => f.Index)]);

    /// <summary>"Move to Unknown" for the ticked files: they leave their creators.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveSelectedToUnknownAsync() => MoveToUnknownAsync([.. TickedInTable()]);

    /// <summary>The table's ticked files: the ones with a creator (files ticked in the Unknown panel have the panel's bar).</summary>
    private IEnumerable<int> TickedInTable() => _selected.Where(i => !_unknown.Contains(i));

    /// <summary>The hover "Move to…" on one file.</summary>
    internal void OpenMoveFiles(IReadOnlyList<CreatorFileViewModel> files) => OpenMoveFiles([.. files.Select(f => f.Index)]);

    /// <summary>The picker for these files: their suggestion (for unknown files), creators nearby, "Unknown creator", a new one.</summary>
    private void OpenMoveFiles(IReadOnlyList<int> indices)
    {
        if (indices.Count == 0)
        {
            return;
        }

        var title = indices.Count == 1 ? $"Move {FileName(_reviewFiles[indices[0]].RelativePath)} to" : $"Move {Plural(indices.Count, "file")} to";
        var current = indices.Select(i => _reviewFiles[i].Match).Select(m => m is { IsConfident: true } ? m.Key : null).Distinct().ToList();
        var exceptKey = current is [{ } only] ? only : null;
        var suggestions = indices.Select(i => _reviewFiles[i].Match is { IsConfident: false } m ? m.Name : null).Distinct().ToList();
        var suggested = suggestions is [{ } one] ? one : null;
        var anyAttributed = current.Any(k => k is not null);
        Picker = MakePicker(title, MoveNote, exceptKey, creator => MoveFilesToAsync(indices, creator),
            new PickerContext(suggested, suggested is null ? null : "suggested", Nearby(indices, exceptKey)),
            toUnknown: anyAttributed ? () => MoveToUnknownAsync(indices) : null, ruleText: null);
    }

    /// <summary>⋯ → Move files to…: every file of the row, ticked, then the picker.</summary>
    internal void MoveAllFiles(CreatorRowViewModel row)
    {
        row.IsExpanded = true;
        row.FileFilter = "";
        SetSelected(row.Files, true);
        MoveSelected();
    }

    /// <summary>⋯ → Merge into…: the same picker, for the whole creator (its files and rules).</summary>
    internal void OpenMerge(CreatorRowViewModel row) =>
        Picker = MakePicker($"Merge {row.Name} into", "Its files and rules go to the creator you pick, like renaming it to that name.",
            row.Summary.Key, into =>
            {
                Picker = null;
                return MergeAsync(row.Name, into);
            },
            new PickerContext(row.Summary.PossibleDuplicateOf, "same name", Nearby(row.Summary.Files, row.Summary.Key)), toUnknown: null, ruleText: null);

    private async Task MoveFilesToAsync(IReadOnlyList<int> indices, string creator)
    {
        Picker = null;
        var fileNames = indices.Select(i => FileName(_reviewFiles[i].RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var emptied = EmptiedBy(indices, CreatorNames.KeyOf(creator));
        FileAssignment? previous = null;
        if (await TrySaveAsync(async () =>
        {
            previous = await creators.AssignFilesAsync(fileNames, creator, Now);
            _selected.ExceptWith(indices); // before the reload, which rebuilds the ticks from it
        }) && previous is { } before)
        {
            SetNotice($"Moved {Plural(indices.Count, "file")} to {creator.Trim()}.{emptied}", () => creators.RestoreFilesAsync(before, Now));
        }
    }

    /// <summary>"Move to Unknown": the files leave their creators and get none, whatever their names say.</summary>
    internal async Task MoveToUnknownAsync(IReadOnlyList<int> indices)
    {
        Picker = null;
        // Files already unknown stay as the detector left them: listing them would hide their groups' suggestions.
        indices = [.. indices.Where(i => !_unknown.Contains(i))];
        if (indices.Count == 0)
        {
            return;
        }

        var fileNames = indices.Select(i => FileName(_reviewFiles[i].RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var emptied = EmptiedBy(indices, intoKey: null);
        FileAssignment? previous = null;
        if (await TrySaveAsync(async () =>
        {
            previous = await creators.MoveToUnknownAsync(fileNames, Now);
            _selected.ExceptWith(indices);
        }) && previous is { } before)
        {
            SetNotice($"Moved {Plural(indices.Count, "file")} to Unknown.{emptied}", () => creators.RestoreFilesAsync(before, Now));
        }
    }

    /// <summary>" velvetcc has no files left, so it left the list.": creators these files are all of.</summary>
    private string EmptiedBy(IReadOnlyCollection<int> indices, string? intoKey)
    {
        var moving = indices.ToHashSet();
        var emptied = _allRows
            .Where(r => r.Summary.Key != intoKey && r.Summary.Files.Count > 0 && r.Summary.Files.All(moving.Contains))
            .Select(r => r.Name).ToList();
        return emptied switch
        {
            [] => "",
            [var one] => $" {one} has no files left, so it left the list.",
            _ => $" {string.Join(", ", emptied)} have no files left, so they left the list.",
        };
    }

    internal Task ResetFileAsync(CreatorFileViewModel file) =>
        SaveAsync(() => creators.ResetFilesAsync([file.FileName]));

    private CreatorPickerViewModel MakePicker(string title, string note, string? exceptKey, Func<string, Task> choose,
        PickerContext context, Func<Task>? toUnknown, string? ruleText)
    {
        var withFiles = _allRows.Select(r => (r.Name, r.Summary.Files.Count)).ToList();
        var keys = withFiles.Select(c => CreatorNames.KeyOf(c.Name)).ToHashSet(StringComparer.Ordinal);
        var all = withFiles
            .Concat(_knownCreators.Where(n => keys.Add(CreatorNames.KeyOf(n))).Select(n => (n, 0))) // confirmed, no files yet
            .Where(c => exceptKey is null || CreatorNames.KeyOf(c.Item1) != exceptKey)
            .ToList();
        var suggested = context.Suggested is { } s && (exceptKey is null || CreatorNames.KeyOf(s) != exceptKey) ? context : context with { Suggested = null };
        return new CreatorPickerViewModel(title, note, all, choose, suggested, toUnknown, ruleText);
    }

    [RelayCommand]
    private void ClosePicker() => Picker = null;

    private void UpdateSelectionCounts()
    {
        SelectedCount = _selected.Count(i => !_unknown.Contains(i));
        SelectedLooseCount = PanelFiles.Count(f => f.IsSelected);
    }

    // ----- Saving and Undo -----

    [RelayCommand]
    private Task UndoAsync() => _undo is { } undo ? SaveAsync(undo) : Task.CompletedTask;

    private void SetNotice(string text, Func<Task> undo)
    {
        Notice = text;
        _undo = undo;
    }

    private async Task SaveAsync(Func<Task> save) => await TrySaveAsync(save);

    /// <summary>Saves one correction and detects again. False when it didn't run or failed (the error is shown).</summary>
    private async Task<bool> TrySaveAsync(Func<Task> save)
    {
        if (IsWorking)
        {
            return false;
        }

        IsBusy = true;
        Error = null;
        Notice = null;
        _undo = null;
        try
        {
            await save();
            Changed = true;
            await DetectAsync();
            return true;
        }
        catch (Exception e)
        {
            // The database is local; a failure here is unexpected, but it must not take the screen down.
            LogSaveFailed(logger, e);
            Error = $"That couldn't be saved: {e.Message}";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyView()
    {
        IEnumerable<CreatorRowViewModel> rows = Filter switch
        {
            CreatorFilter.NeedsReview => _allRows.Where(r => r.NeedsReview),
            CreatorFilter.Confirmed => _allRows.Where(r => r.IsConfirmed),
            _ => _allRows,
        };

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            rows = rows.Where(r => r.Name.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase));
        }

        var byName = StringComparer.CurrentCultureIgnoreCase;
        List<CreatorRowViewModel> shown = Sort switch
        {
            CreatorSort.LeastSure => [.. rows.OrderBy(r => r.Summary.Confidence).ThenBy(r => r.Name, byName)],
            CreatorSort.MostSure => [.. rows.OrderByDescending(r => r.Summary.Confidence).ThenBy(r => r.Name, byName)],
            CreatorSort.Name => [.. rows.OrderBy(r => r.Name, byName)],
            _ => [.. rows], // the summary's order: most files first
        };
        _rows.SyncTo(shown);
        RebuildLines();
        UpdateCreatorChecks();
    }

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>"Mods\PixelPeach\Collab\": the folder the file is in, as the file list shows it.</summary>
    private static string FolderOf(string path)
    {
        var cut = path.LastIndexOfAny(['\\', '/']);
        return cut < 0 ? @"Mods\" : $@"Mods\{path[..cut].Replace('/', '\\')}\";
    }

    internal static string Plural(int count, string noun) =>
        count == 1 ? $"1 {noun}" : $"{count.ToString("N0", CultureInfo.CurrentCulture)} {noun}s";

    [LoggerMessage(Level = LogLevel.Error, Message = "Saving a creator correction failed")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception);
}
