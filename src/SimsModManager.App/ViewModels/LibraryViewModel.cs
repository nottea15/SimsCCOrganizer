using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.App.Services;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The center pane: filters the loaded items by scope and search, groups and sorts them, and lays them out as rows
/// of cards for the current width. Also owns the selection (click, Ctrl+click, Shift+click).
/// </summary>
public sealed partial class LibraryViewModel(IThumbnailCache thumbnails, ISystemShell shell, TimeProvider time) : ViewModelBase
{
    public const double CardMinWidth = 150;
    public const double CardGap = 12;

    private readonly Dictionary<long, CardViewModel> _cards = [];
    private readonly HashSet<long> _selected = [];
    private IReadOnlyList<LibraryItem> _all = [];
    private IReadOnlyList<LibraryGroup> _groups = [];
    private List<LibraryItem> _visible = []; // display order, for Shift+click ranges
    private DateTime _recentSince = DateTime.MaxValue;
    private string _appliedSearch = "";
    private long? _anchorId; // the last clicked file: an id, so it survives the cards being rebuilt by a rescan
    private CancellationTokenSource? _searchDelay;

    /// <summary>Typing pauses this long before the list updates, so fast typing doesn't redo the work per key.</summary>
    internal TimeSpan SearchDelay { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>For tests: completes when the last search change has been applied (or superseded).</summary>
    internal Task PendingSearch { get; private set; } = Task.CompletedTask;

    public event EventHandler? SelectionChanged;

    /// <summary>Disable / Enable / Delete from the context menu, for the selected cards.</summary>
    public event EventHandler<FileActionRequest>? ActionRequested;

    /// <summary>"Merge into one package…" on the selection.</summary>
    public event EventHandler<IReadOnlyList<LibraryItem>>? MergeRequested;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial LibraryScope Scope { get; private set; } = LibraryScope.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroupedByCreator), nameof(IsGroupedByCategory), nameof(IsGroupedByFolder))]
    public partial GroupBy GroupBy { get; set; } = GroupBy.Creator;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortText))]
    public partial SortOrder Sort { get; set; } = SortOrder.DateAdded;

    /// <summary>Set by the view: the width the cards can use. Changing the card count per row rebuilds the rows.</summary>
    [ObservableProperty]
    public partial double AvailableWidth { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<LibraryRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(IsEmpty))]
    public partial int MatchCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasItems { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RevealInExplorerCommand), nameof(CopyPathsCommand), nameof(ClearSelectionCommand),
        nameof(DisableCommand), nameof(EnableCommand), nameof(TrashCommand), nameof(MergeCommand))]
    public partial IReadOnlyList<LibraryItem> SelectedItems { get; private set; } = [];

    public string Title => Scope.Title;
    public string CountText => MatchCount == 1 ? "1 item" : $"{MatchCount.ToString("N0", CultureInfo.CurrentCulture)} items";

    /// <summary>A loaded library where nothing matches: the view says so instead of showing a blank pane.</summary>
    public bool IsEmpty => HasItems && MatchCount == 0;

    public bool IsGroupedByCreator => GroupBy == GroupBy.Creator;
    public bool IsGroupedByCategory => GroupBy == GroupBy.Category;
    public bool IsGroupedByFolder => GroupBy == GroupBy.Folder;

    public string SortText => "Sort: " + Sort switch
    {
        SortOrder.Name => "Name",
        SortOrder.Size => "Size",
        SortOrder.DateModified => "Date modified",
        _ => "Date added",
    };

    /// <summary>Cards per row for <see cref="AvailableWidth"/>: as many as fit at the minimum width; they stretch to fill.</summary>
    public int Columns => Math.Max(1, (int)((AvailableWidth + CardGap) / (CardMinWidth + CardGap)));


    public IReadOnlyList<LibraryGroup> Groups => _groups;

    /// <summary>
    /// Replaces the items (after a scan), optionally showing <paramref name="scope"/> (one rebuild instead of two).
    /// Selection is kept for items that are still there, and re-announced, because their data may have changed.
    /// </summary>
    public void Load(IReadOnlyList<LibraryItem> items, LibraryScope? scope = null)
    {
        _all = items;
        _recentSince = LibraryQuery.RecentSince(items, time.GetUtcNow());

        var ids = items.Select(i => i.Id).ToHashSet();
        foreach (var gone in _cards.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            _cards[gone].Dispose();
            _cards.Remove(gone);
        }

        HasItems = items.Count > 0;
        if (scope is not null)
        {
            Scope = scope;
        }

        Refresh();
        SelectionUpdated(); // same ids, new data: the details pane must not keep showing the old file
    }

    public void ShowScope(LibraryScope scope)
    {
        Scope = scope;
        Refresh();
    }

    [RelayCommand]
    private void SetGroupBy(GroupBy groupBy) => GroupBy = groupBy;

    [RelayCommand]
    private void SetSort(SortOrder sort) => Sort = sort;

    partial void OnGroupByChanged(GroupBy value) => Refresh();

    partial void OnSortChanged(SortOrder value) => Refresh();

    partial void OnAvailableWidthChanged(double oldValue, double newValue)
    {
        var before = Math.Max(1, (int)((oldValue + CardGap) / (CardMinWidth + CardGap)));
        if (before != Columns || Rows.Count == 0)
        {
            BuildRows();
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        // Debounce: each keystroke cancels the previous wait, so only a pause in typing applies the search.
        // Cancelling runs the pending delay's callback right away, so the source can be disposed after it.
        _searchDelay?.Cancel();
        _searchDelay?.Dispose();
        _searchDelay = new CancellationTokenSource();
        PendingSearch = ApplySearchAfterDelayAsync(value, _searchDelay.Token);
    }

    private async Task ApplySearchAfterDelayAsync(string search, CancellationToken ct)
    {
        try
        {
            await Task.Delay(SearchDelay, time, ct);
        }
        catch (OperationCanceledException)
        {
            return; // another keystroke came first
        }

        _appliedSearch = search;
        Refresh();
    }

    private void Refresh()
    {
        var matches = LibraryQuery.Filter(_all, Scope, _appliedSearch, _recentSince);
        _groups = LibraryQuery.Group(matches, GroupBy, Sort);
        _visible = [.. _groups.SelectMany(g => g.Items)];
        MatchCount = _visible.Count;

        // Hidden items drop out of the selection: actions only ever apply to what's on screen.
        var visibleIds = _visible.Select(i => i.Id).ToHashSet();
        if (_selected.RemoveWhere(id => !visibleIds.Contains(id)) > 0)
        {
            SelectionUpdated();
        }

        BuildRows();
    }

    private void BuildRows()
    {
        var columns = Columns;
        var rows = new List<LibraryRow>();
        foreach (var group in _groups)
        {
            rows.Add(new GroupHeaderRow(group, this, isFirst: rows.Count == 0));
            foreach (var chunk in group.Items.Chunk(columns))
            {
                rows.Add(new CardRow([.. chunk.Select(Card)], columns));
            }
        }

        // A new list, not edits to the old one: the view re-realizes visible rows once instead of per change.
        Rows = rows;
    }

    private CardViewModel Card(LibraryItem item)
    {
        // A rescan creates new LibraryItem objects for every file; only a real change (the indexed data or the
        // duplicate flag, compared by value) makes the old card and its thumbnail stale.
        if (!_cards.TryGetValue(item.Id, out var card) || card.Item.File != item.File || card.Item.IsDuplicate != item.IsDuplicate)
        {
            card?.Dispose(); // the file changed in a rescan: its old card (and thumbnail) is stale
            card = new CardViewModel(item, this, thumbnails) { IsSelected = _selected.Contains(item.Id) };
            _cards[item.Id] = card;
        }

        return card;
    }

    /// <summary>A click on a card. Ctrl toggles it, Shift selects the range from the last clicked card.</summary>
    public void Click(CardViewModel card, bool toggle, bool range)
    {
        if (range && _anchorId is { } anchorId && _visible.FindIndex(i => i.Id == anchorId) is >= 0 and var from && _visible.FindIndex(i => i.Id == card.Item.Id) is >= 0 and var to)
        {
            if (!toggle)
            {
                _selected.Clear();
            }

            foreach (var item in _visible.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1))
            {
                _selected.Add(item.Id);
            }
        }
        else if (toggle)
        {
            if (!_selected.Remove(card.Item.Id))
            {
                _selected.Add(card.Item.Id);
            }

            _anchorId = card.Item.Id;
        }
        else
        {
            _selected.Clear();
            _selected.Add(card.Item.Id);
            _anchorId = card.Item.Id;
        }

        SelectionUpdated();
    }

    /// <summary>Right-click: act on the selection if the card is in it, otherwise on just this card.</summary>
    public void PrepareContextMenu(CardViewModel card)
    {
        if (!_selected.Contains(card.Item.Id))
        {
            Click(card, toggle: false, range: false);
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        _selected.UnionWith(_visible.Select(i => i.Id));
        SelectionUpdated();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ClearSelection()
    {
        _selected.Clear();
        _anchorId = null;
        SelectionUpdated();
    }

    [RelayCommand]
    private void SelectGroup(GroupHeaderRow header)
    {
        _selected.Clear();
        _selected.UnionWith(header.Group.Items.Select(i => i.Id));
        SelectionUpdated();
    }

    [RelayCommand(CanExecute = nameof(HasSingleSelection))]
    private void RevealInExplorer() => shell.RevealInExplorer(SelectedItems[0].FullPath);

    [RelayCommand(CanExecute = nameof(AnyEnabledSelected))]
    private void Disable() => ActionRequested?.Invoke(this, new FileActionRequest(FileAction.Disable, SelectedItems));

    [RelayCommand(CanExecute = nameof(AnyDisabledSelected))]
    private void Enable() => ActionRequested?.Invoke(this, new FileActionRequest(FileAction.Enable, SelectedItems));

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Trash() => ActionRequested?.Invoke(this, new FileActionRequest(FileAction.Trash, SelectedItems));

    /// <summary>"Merge into one package…": the dialog checks which of the picked files can go in.</summary>
    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void Merge() => MergeRequested?.Invoke(this, SelectedItems);

    private bool CanMerge() => SelectedItems.Count(i => i.File.Kind == Core.Files.FileKind.Package && !i.IsDisabled) >= 2;

    private bool AnyEnabledSelected() => SelectedItems.Any(i => !i.IsDisabled);

    private bool AnyDisabledSelected() => SelectedItems.Any(i => i.IsDisabled);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyPaths() => shell.CopyTextAsync(string.Join(Environment.NewLine, SelectedItems.Select(i => i.FullPath)));

    private bool HasSelection() => SelectedItems.Count > 0;

    private bool HasSingleSelection() => SelectedItems.Count == 1;

    private void SelectionUpdated()
    {
        foreach (var card in _cards.Values)
        {
            card.IsSelected = _selected.Contains(card.Item.Id);
        }

        // In display order, so "first selected" means the top-left one.
        SelectedItems = [.. _visible.Where(i => _selected.Contains(i.Id))];
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
