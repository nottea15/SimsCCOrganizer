using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.App.Services;
using SimsModManager.Core.Locking;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The center pane: filters the loaded items by scope and search, groups and sorts them, and lays them out as rows
/// of cards for the current width. Also owns the selection (click, Ctrl+click, Shift+click).
/// </summary>
public sealed partial class LibraryViewModel(IThumbnailCache thumbnails, ISystemShell shell, TimeProvider time) : ViewModelBase
{
    public const double CardMinWidth = 150;
    public const double CardGap = 12;

    /// <summary>Above this many added and removed rows, the row list is replaced instead of edited.</summary>
    private const int MaxInPlaceRowEdits = 200;

    private readonly Dictionary<long, CardViewModel> _cards = [];
    private readonly HashSet<long> _selected = [];
    private IReadOnlyList<LibraryItem> _all = [];
    private IReadOnlyList<LibraryGroup> _groups = [];
    private List<LibraryItem> _visible = []; // display order, for Shift+click ranges
    private DateTime _recentSince = DateTime.MaxValue;
    private string _appliedSearch = "";
    private long? _anchorId; // the last clicked file: an id, so it survives the cards being rebuilt by a rescan
    private CancellationTokenSource? _searchDelay;
    private Func<Task>? _undoNotice;

    /// <summary>Typing pauses this long before the list updates, so fast typing doesn't redo the work per key.</summary>
    internal TimeSpan SearchDelay { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>For tests: completes when the last search change has been applied (or superseded).</summary>
    internal Task PendingSearch { get; private set; } = Task.CompletedTask;

    public event EventHandler? SelectionChanged;

    /// <summary>Disable / Enable / Delete from the context menu, for the selected cards.</summary>
    public event EventHandler<FileActionRequest>? ActionRequested;

    /// <summary>"Merge into one package…" on the selection.</summary>
    public event EventHandler<IReadOnlyList<LibraryItem>>? MergeRequested;

    /// <summary>Lock / Unlock from the card menu or a folder header; "Forget it" for a missing locked folder.</summary>
    public event EventHandler<LockRequest>? LockRequested;

    /// <summary>What the user locked. Folder headers read it; the items carry their own state (<see cref="SetLocks"/>).</summary>
    public LockSet Locks { get; private set; } = LockSet.Empty;

    /// <summary>Locked folders that aren't on disk any more: the Locked list says so, with "Forget it".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsMissingLocks))]
    public partial IReadOnlyList<string> MissingLockedFolders { get; private set; } = [];

    public bool ShowsMissingLocks => Scope.Kind == ScopeKind.Locked && MissingLockedFolders.Count > 0;

    /// <summary>Files locked on their own or with their folder: the sidebar's "Locked" count.</summary>
    public int LockedCount => _all.Count(i => i.IsLocked);

    /// <summary>"Locked 3 files." with Undo, after a lock or unlock (they change no files, so they aren't in History).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; private set; }

    public bool HasNotice => Notice is not null;

    /// <summary>Card menu: "Lock" for one file, "Lock 3 files" for a selection (counting the ones not locked yet).</summary>
    public string LockMenuText => MenuText("Lock", SelectedItems.Count(i => !i.IsLocked));

    public string UnlockMenuText => MenuText("Unlock", SelectedItems.Count(i => i.IsLockedOnItsOwn));

    /// <summary>Everything selected is locked by its folder only: the menu says so instead of offering Lock or Unlock.</summary>
    public bool IsSelectionLockedWithFolder => SelectedItems.Count > 0 && SelectedItems.All(i => i.LockedWithFolder is not null && !i.IsLockedOnItsOwn);

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(ShowsMissingLocks))]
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
        nameof(DisableCommand), nameof(EnableCommand), nameof(TrashCommand), nameof(MergeCommand),
        nameof(LockFilesCommand), nameof(UnlockFilesCommand), nameof(MoveToCategoryCommand), nameof(ResetCategoryCommand))]
    [NotifyPropertyChangedFor(nameof(LockMenuText), nameof(UnlockMenuText), nameof(IsSelectionLockedWithFolder), nameof(MoveToCategoryMenuText))]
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
    public void Load(IReadOnlyList<LibraryItem> items, LibraryScope? scope = null, LockSet? locks = null, IReadOnlyList<string>? missingLockedFolders = null)
    {
        _all = items;
        Locks = locks ?? Locks;
        MissingLockedFolders = missingLockedFolders ?? MissingLockedFolders;
        foreach (var item in items)
        {
            item.ApplyLocks(Locks);
        }

        _recentSince = LibraryQuery.RecentSince(items, time.GetUtcNow());
        BuildFilterOptions();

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

    /// <summary>
    /// New locks (after a lock or unlock): every item, card and folder header shows them, without reloading the
    /// library. In the Locked list, an unlocked file drops out.
    /// </summary>
    public void SetLocks(LockSet locks, IReadOnlyList<string> missingFolders)
    {
        Locks = locks;
        MissingLockedFolders = missingFolders;
        foreach (var item in _all)
        {
            if (item.ApplyLocks(locks) && _cards.TryGetValue(item.Id, out var card))
            {
                card.ShowLock(item);
            }
        }

        BuildFilterOptions(); // the Status filter's Locked count
        Refresh();
        OnPropertyChanged(nameof(LockMenuText));
        OnPropertyChanged(nameof(UnlockMenuText));
        OnPropertyChanged(nameof(IsSelectionLockedWithFolder));
        LockFilesCommand.NotifyCanExecuteChanged();
        UnlockFilesCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Shows <paramref name="text"/> above the grid; Undo runs <paramref name="undo"/>.</summary>
    public void ShowNotice(string text, Func<Task> undo)
    {
        Notice = text;
        _undoNotice = undo;
    }

    [RelayCommand]
    private async Task UndoNotice()
    {
        var undo = _undoNotice;
        DismissNotice();
        if (undo is not null)
        {
            await undo();
        }
    }

    [RelayCommand]
    private void DismissNotice()
    {
        Notice = null;
        _undoNotice = null;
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
        if (HasFilters)
        {
            matches.RemoveAll(i => !PassesFilters(i));
        }

        OnPropertyChanged(nameof(HasFilters));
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

        // A row showing exactly what it showed before is reused, so the list keeps its controls: after a rescan or
        // a file operation only the rows that changed are built again, instead of every row on screen.
        var oldHeaders = new Dictionary<(GroupBy, string), GroupHeaderRow>();
        var oldCardRows = new Dictionary<CardViewModel, CardRow>(ReferenceEqualityComparer.Instance);
        foreach (var row in Rows)
        {
            if (row is GroupHeaderRow header)
            {
                oldHeaders.TryAdd((header.Group.Kind, header.Group.Key), header);
            }
            else if (row is CardRow { Cards.Count: > 0 } cardRow)
            {
                oldCardRows.TryAdd(cardRow.Cards[0], cardRow);
            }
        }

        var rows = new List<LibraryRow>();
        foreach (var group in _groups)
        {
            var isFirst = rows.Count == 0;
            if (oldHeaders.TryGetValue((group.Kind, group.Key), out var header) && header.ShowsSameAs(group, isFirst))
            {
                header.Group = group; // same title and count, but "select group" needs the new items
            }
            else
            {
                header = new GroupHeaderRow(group, this, isFirst);
            }

            rows.Add(header);
            foreach (var chunk in group.Items.Chunk(columns))
            {
                var cards = chunk.Select(Card).ToList();
                rows.Add(oldCardRows.TryGetValue(cards[0], out var old) && old.Columns == columns && old.Cards.SequenceEqual(cards)
                    ? old
                    : new CardRow(cards, columns));
            }
        }

        // Few changes are applied in place. Many (a new search, another grouping, a big group moving far) replace the
        // list: one reset is cheaper for the view than thousands of single edits.
        if (Rows is ObservableCollection<LibraryRow> current && CollectionSync.EditCount(current, rows) <= MaxInPlaceRowEdits)
        {
            current.SyncTo(rows);
        }
        else
        {
            Rows = new ObservableCollection<LibraryRow>(rows);
        }
    }

    private CardViewModel Card(LibraryItem item)
    {
        // A rescan creates new LibraryItem objects for every file; only a real change (the indexed data, the
        // duplicate flag, or a renamed category's tag, compared by value) makes the old card stale.
        if (!_cards.TryGetValue(item.Id, out var card) || card.Item.File != item.File || card.Item.IsDuplicate != item.IsDuplicate
            || card.Item.Tag != item.Tag)
        {
            card?.Dispose(); // the file changed in a rescan: its old card (and thumbnail) is stale
            card = new CardViewModel(item, this, thumbnails) { IsSelected = _selected.Contains(item.Id) };
            _cards[item.Id] = card;
        }

        card.ShowLock(item);
        return card;
    }

    /// <summary>Marks the cards of the files a running batch changes (null: none). Cards not built yet stay plain.</summary>
    public void SetChanging(IReadOnlyCollection<long>? ids)
    {
        foreach (var card in _cards.Values)
        {
            card.IsChanging = ids?.Contains(card.Item.Id) == true;
        }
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
        if (CategoryPicker is not null)
        {
            CategoryPicker = null; // Escape closes the picker first
            return;
        }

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

    [RelayCommand(CanExecute = nameof(AnyUnlockedSelected))]
    private void LockFiles() =>
        LockRequested?.Invoke(this, new LockRequest(LockAction.LockFiles, [.. SelectedItems.Where(i => !i.IsLocked).Select(i => i.Id)]));

    [RelayCommand(CanExecute = nameof(AnyLockedOnItsOwnSelected))]
    private void UnlockFiles() =>
        LockRequested?.Invoke(this, new LockRequest(LockAction.UnlockFiles, [.. SelectedItems.Where(i => i.IsLockedOnItsOwn).Select(i => i.Id)]));

    [RelayCommand]
    private void LockFolder(GroupHeaderRow header)
    {
        if (header.CanLockFolder)
        {
            LockRequested?.Invoke(this, LockRequest.ForFolder(LockAction.LockFolder, header.Folder));
        }
    }

    /// <summary>"Use as category folder…" (the folder) or "Change…" on a category's folder (that category): open Categories.</summary>
    public event EventHandler<CategoryFolderRequest>? CategoryFolderRequested;

    /// <summary>The library's category names (and own folders), from the items it shows.</summary>
    internal CategoryLabels Names => _all.Count > 0 ? _all[0].CategoryNames : CategoryLabels.Default;

    // ---- "Move to category…" (Feature D) ----

    /// <summary>Put files in another category, or back in the detected one: the shell saves it and reloads.</summary>
    public event EventHandler<CategoryAssignRequest>? CategoryAssignRequested;

    /// <summary>The open "Move to category…" picker, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCategoryPickerOpen))]
    public partial CategoryPickerViewModel? CategoryPicker { get; private set; }

    public bool IsCategoryPickerOpen => CategoryPicker is not null;

    public string MoveToCategoryMenuText => SelectedItems.Count > 1 ? $"Move {SelectedItems.Count:N0} files to category…" : "Move to category…";

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveToCategory()
    {
        var ids = SelectedItems.Select(i => i.Id).ToList();
        CategoryPicker = new CategoryPickerViewModel(Names, SelectedItems, _all,
            key => Assign(new CategoryAssignRequest(ids, key)),
            name => Assign(new CategoryAssignRequest(ids, null, name)));
    }

    /// <summary>Back to what the app detected, for the selected files the user had put in a category.</summary>
    [RelayCommand(CanExecute = nameof(AnyAssignedSelected))]
    private void ResetCategory() =>
        CategoryAssignRequested?.Invoke(this, new CategoryAssignRequest([.. SelectedItems.Where(i => i.IsAssigned).Select(i => i.Id)], null));

    [RelayCommand]
    private void CloseCategoryPicker() => CategoryPicker = null;

    private Task Assign(CategoryAssignRequest request)
    {
        CategoryPicker = null;
        CategoryAssignRequested?.Invoke(this, request);
        return Task.CompletedTask;
    }

    private bool AnyAssignedSelected() => SelectedItems.Any(i => i.IsAssigned);

    [RelayCommand]
    private void UseAsCategoryFolder(GroupHeaderRow header)
    {
        if (header.CanUseAsCategoryFolder)
        {
            CategoryFolderRequested?.Invoke(this, new CategoryFolderRequest(header.Folder, null));
        }
    }

    [RelayCommand]
    private void ChangeCategoryFolder(GroupHeaderRow header)
    {
        if (header.CategoryFolderOf is { } key)
        {
            CategoryFolderRequested?.Invoke(this, new CategoryFolderRequest(null, key));
        }
    }

    [RelayCommand]
    private void UnlockFolder(GroupHeaderRow header)
    {
        if (header.LockedBy is { } folder)
        {
            LockRequested?.Invoke(this, LockRequest.ForFolder(LockAction.UnlockFolder, folder));
        }
    }

    /// <summary>"Forget it": a locked folder that's gone is unlocked (the lock would only guard a path that's empty now).</summary>
    [RelayCommand]
    private void ForgetLockedFolder(string folder) => LockRequested?.Invoke(this, LockRequest.ForFolder(LockAction.UnlockFolder, folder));

    private bool AnyUnlockedSelected() => SelectedItems.Any(i => !i.IsLocked);

    private bool AnyLockedOnItsOwnSelected() => SelectedItems.Any(i => i.IsLockedOnItsOwn);

    private static string MenuText(string verb, int count) => count > 1 ? $"{verb} {count:N0} files" : verb;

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
