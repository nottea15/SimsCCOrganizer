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

/// <summary>
/// The Organize wizard's "Review detected creators" step (Figma frame 03, row actions in design/creator-actions.html).
/// Detects creators over the library's files with the saved rules, shows one row per creator and the Unknown panel,
/// and saves each correction at once as a rule (they apply to every later load and scan, not only to this organize
/// run), then detects again. Corrections: Confirm, Rename / Merge into, "Not a creator", ticking files and "Move
/// to…" (an existing or a new creator), rules for unknown clusters. The last one can be undone from the notice bar.
/// </summary>
public sealed partial class CreatorReviewViewModel(
    CreatorRepository creators, IReadOnlyList<IndexedFile> files, TimeProvider time, ILogger logger, CategoryLabels? names = null) : ViewModelBase
{
    /// <summary>The library's category names, for the file tags.</summary>
    internal CategoryLabels Names { get; } = names ?? CategoryLabels.Default;

    /// <summary>The Unknown panel lists this many loose files, then "and N more".</summary>
    public const int MaxLooseFiles = 40;

    private const string MoveNote = "Remembered for these file names, so they stay with the creator after rescans and moves.";

    private IReadOnlyList<CreatorRowViewModel> _allRows = [];
    private List<ReviewFile> _reviewFiles = [];
    private IReadOnlyList<string> _knownCreators = [];

    // The selection and opened rows are kept by file index and creator key, so they survive the reload after each save.
    private readonly HashSet<int> _selected = [];
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly HashSet<string> _checked = new(StringComparer.Ordinal);
    private bool _selecting;
    private Func<Task>? _undo;

    private readonly ObservableCollection<CreatorRowViewModel> _rows = [];

    /// <summary>The rows shown (filtered and sorted). Updated in place, so rows that stay keep their controls.</summary>
    public IReadOnlyList<CreatorRowViewModel> Rows => _rows;
    public IReadOnlyList<UnknownClusterViewModel> Clusters { get; private set; } = [];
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
    public string SelectionText => SelectedCount == 1 ? "1 file selected" : $"{SelectedCount.ToString("N0", CultureInfo.CurrentCulture)} files selected";

    /// <summary>Ticked loose files: the Unknown panel's own "Assign to…" bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLooseSelection), nameof(LooseSelectionText))]
    public partial int SelectedLooseCount { get; private set; }

    public bool HasLooseSelection => SelectedLooseCount > 0;
    public string LooseSelectionText => $"{SelectedLooseCount.ToString("N0", CultureInfo.CurrentCulture)} selected";

    /// <summary>Ticked creators (hidden by the filter too): the "Confirm N" bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckedCreators), nameof(CheckedText), nameof(ConfirmCheckedText))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCheckedCommand))]
    public partial int CheckedCount { get; private set; }

    public bool HasCheckedCreators => CheckedCount > 0;
    public string CheckedText => CheckedCount == 1 ? "1 creator selected" : $"{CheckedCount.ToString("N0", CultureInfo.CurrentCulture)} creators selected";
    public string ConfirmCheckedText => $"✓ Confirm {CheckedCount.ToString("N0", CultureInfo.CurrentCulture)}";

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
    public partial string NeedsReviewText { get; private set; } = "Needs review";

    [ObservableProperty]
    public partial string ConfirmedText { get; private set; } = "Confirmed";

    [ObservableProperty]
    public partial string UnknownTitle { get; private set; } = "Unknown creator";

    [ObservableProperty]
    public partial string MoreLooseText { get; private set; } = "";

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
        var (review, reviewFiles) = await Task.Run(() =>
        {
            var matches = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(f.RelativePath, f.Zone))], rules);
            var reviewFiles = files.Select((f, i) => new ReviewFile(f.RelativePath, f.Zone, matches[i], f.Classification)).ToList();
            return (CreatorReview.Summarize(reviewFiles, rules.KnownCreators), reviewFiles);
        });

        _reviewFiles = reviewFiles;
        _knownCreators = rules.KnownCreators;
        _checked.IntersectWith(review.Creators.Where(c => !c.IsConfirmed).Select(c => c.Key)); // confirmed ones lose their tick
        _selecting = true; // building rows and files restores their ticks; count once at the end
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
                    row = new CreatorRowViewModel(c, this) { IsExpanded = _expanded.Contains(c.Key) };
                }

                row.IsChecked = _checked.Contains(c.Key);
                return row;
            })];
            LooseFiles = [.. review.LooseFiles.Take(MaxLooseFiles).Select(i => MakeFile(i, row: null))];
        }
        finally
        {
            _selecting = false;
        }

        Clusters = [.. review.Clusters.Select(c => new UnknownClusterViewModel(c, this))];
        IgnoredNames = [.. rules.NotCreators.Select(n => new IgnoredName(n, new AsyncRelayCommand(() => RestoreNameAsync(n))))];
        MoreLooseText = review.LooseFiles.Count > MaxLooseFiles ? $"and {review.LooseFiles.Count - MaxLooseFiles:N0} more" : "";
        OnPropertyChanged(nameof(Clusters));
        OnPropertyChanged(nameof(LooseFiles));
        OnPropertyChanged(nameof(IgnoredNames));
        OnPropertyChanged(nameof(HasIgnoredNames));

        var confirmed = _allRows.Count(r => r.IsConfirmed);
        var needsReview = _allRows.Count(r => r.NeedsReview);
        AllText = $"All {_allRows.Count:N0}";
        NeedsReviewText = $"Needs review {needsReview:N0}";
        ConfirmedText = $"Confirmed {confirmed:N0}";
        Subtitle = $"{Plural(_allRows.Count, "creator")} found · {needsReview:N0} need a look · corrections become reusable rules";
        UnknownTitle = $"Unknown creator – {Plural(review.UnknownFiles, "file")}";
        FooterText = $"{confirmed:N0} confirmed · {_allRows.Count - confirmed:N0} pending · {review.UnknownFiles:N0} unknown → _Unknown Creator";
        ApplyView();
        UpdateSelectionCounts();
    }

    [RelayCommand]
    private Task ConfirmAllHighAsync() =>
        ConfirmManyAsync([.. _allRows.Where(r => !r.IsConfirmed && r.Summary.Confidence >= CreatorSummary.HighConfidence).Select(r => r.Name)]);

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

    internal Task AssignAsync(UnknownClusterViewModel cluster) => SaveAsync(() =>
    {
        if (cluster.Cluster is { Suggestion: { } name, RuleKind: CreatorRuleKind.Prefix, RulePattern: { } prefix })
        {
            return creators.AddRuleAsync(CreatorRuleKind.Prefix, prefix, name, Now);
        }

        // A folder, zip or zip-majority suggestion: confirming the name is enough, the detector then trusts it.
        return cluster.Cluster.Suggestion is { } suggested ? creators.ConfirmAsync([suggested], Now) : Task.CompletedTask;
    });

    internal Task CreateRuleAsync(UnknownClusterViewModel cluster, string creator) => SaveAsync(() =>
        cluster.Cluster is { RuleKind: { } kind, RulePattern: { } pattern }
            ? creators.AddRuleAsync(kind, pattern, creator, Now)
            : Task.CompletedTask);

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
        var setByYou = match?.Evidence.Any(e => e.Signal == CreatorSignal.Assigned) == true;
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
        SetSelected([.. _allRows.Where(r => r.IsExpanded).SelectMany(r => r.Files).Concat(LooseFiles).Where(f => f.IsSelected)], false);
        _selected.Clear(); // files of closed rows too
        UpdateSelectionCounts();
    }

    /// <summary>Escape: closes the picker, or else clears the ticks (files and creators).</summary>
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
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveSelected()
    {
        var title = SelectedCount == 1 ? "Move 1 file to" : $"Move {SelectedCount.ToString("N0", CultureInfo.CurrentCulture)} files to";
        OpenPicker(title, MoveNote, exceptKey: null, MoveSelectedToAsync);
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
        OpenPicker($"Merge {row.Name} into", "Its files and rules go to the creator you pick, like renaming it to that name.",
            row.Summary.Key, into =>
            {
                Picker = null;
                return MergeAsync(row.Name, into);
            });

    private async Task MoveSelectedToAsync(string creator)
    {
        Picker = null;
        var fileNames = _selected.Select(i => FileName(_reviewFiles[i].RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var count = _selected.Count;
        FileAssignment? previous = null;
        if (await TrySaveAsync(async () =>
        {
            previous = await creators.AssignFilesAsync(fileNames, creator, Now);
            _selected.Clear(); // before the reload, which rebuilds the ticks from it
        }) && previous is { } before)
        {
            SetNotice(count == 1 ? $"Moved 1 file to {creator.Trim()}." : $"Moved {count:N0} files to {creator.Trim()}.",
                () => creators.RestoreFilesAsync(before, Now));
        }
    }

    internal Task ResetFileAsync(CreatorFileViewModel file) =>
        SaveAsync(() => creators.ResetFilesAsync([file.FileName]));

    private void OpenPicker(string title, string note, string? exceptKey, Func<string, Task> choose)
    {
        var withFiles = _allRows.Select(r => (r.Name, r.Summary.Files.Count)).ToList();
        var keys = withFiles.Select(c => CreatorNames.KeyOf(c.Name)).ToHashSet(StringComparer.Ordinal);
        var all = withFiles
            .Concat(_knownCreators.Where(n => keys.Add(CreatorNames.KeyOf(n))).Select(n => (n, 0))) // confirmed, no files yet
            .Where(c => exceptKey is null || CreatorNames.KeyOf(c.Item1) != exceptKey)
            .ToList();
        Picker = new CreatorPickerViewModel(title, note, all, choose);
    }

    [RelayCommand]
    private void ClosePicker() => Picker = null;

    private void UpdateSelectionCounts()
    {
        SelectedCount = _selected.Count;
        SelectedLooseCount = LooseFiles.Count(f => f.IsSelected);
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
