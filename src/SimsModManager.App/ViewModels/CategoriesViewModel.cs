using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Files;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Categories screen (design/categories.html): rename categories and subcategories and set a category's short name
/// for <c>{Cat}</c> templates (C), give one its own folder (F), and make or delete categories of the user's own (D). Edits stay here until "Save changes", which saves them all in one go; Cancel
/// drops them. Saving changes no files: they move to the new folders the next time the user organizes. Shown as the
/// shell's overlay, or over the organize wizard ("Names and folders…").
/// </summary>
public sealed partial class CategoriesViewModel : ViewModelBase
{
    private readonly CategoryCatalog _saved;
    private readonly IReadOnlyList<LibraryItem> _items;
    private readonly Func<CategoryCatalog, Task<CategoryCatalog>> _save;
    private long _nextNewId = -1; // new categories get -1, -2, … until saved
    private readonly TaskCompletionSource<CategoryCatalog?> _result = new();
    private readonly bool _loading;

    public CategoriesViewModel(CategoryCatalog saved, IReadOnlyList<LibraryItem> items, Func<CategoryCatalog, Task<CategoryCatalog>> save, CategoryKey? focus = null)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(items);
        _saved = saved;
        _items = items;
        _save = save ?? throw new ArgumentNullException(nameof(save));
        Edited = saved;

        _loading = true;
        Rows = [.. saved.Keys.Select(key => new CategoryRowViewModel(this, key, saved, items.Count(i => Holds(key, i))))];
        _loading = false;
        if (focus is { } key && Rows.FirstOrDefault(r => r.Key == key) is { } row)
        {
            row.IsFocused = true;
            Focused = row;
        }

        RowChanged();
    }

    public ObservableCollection<CategoryRowViewModel> Rows { get; }

    /// <summary>The row the screen was opened at (the sidebar's pencil), for the view to scroll to.</summary>
    public CategoryRowViewModel? Focused { get; }

    /// <summary>The names as edited so far.</summary>
    public CategoryCatalog Edited { get; private set; }

    /// <summary>The saved names, once saved; null when cancelled.</summary>
    public Task<CategoryCatalog?> Result => _result.Task;

    public event EventHandler? Closed;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(IsEnabled))]
    public partial bool IsSaving { get; private set; }

    public bool IsEnabled => !IsSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    public bool HasError => Error.Length > 0;

    /// <summary>Rows whose settings differ from the saved ones, new rows, and deleted categories.</summary>
    public int ChangeCount =>
        Rows.Count(r => Edited.EntryOf(r.Key) != _saved.EntryOf(r.Key)) + _saved.Customs.Count(e => !Edited.Knows(e.Key));

    public string ChangesText => ChangeCount switch
    {
        0 => "No changes",
        1 => "1 change",
        var n => $"{n} changes",
    };

    public bool HasProblems => !Edited.IsValid;

    /// <summary>What the next organize will do about the renames (frame 1's blue notice).</summary>
    public string MoveNotice { get; private set; } = "";

    public bool HasMoveNotice => MoveNotice.Length > 0;

    // ---- own folders (Feature F) ----

    /// <summary>The library's Mods folder: chosen folders must be inside it.</summary>
    public string ModsPath { get; init; } = "";

    /// <summary>How deep the game loads packages (Resource.cfg): a deeper own folder is a problem.</summary>
    public int MaxDepth { get; init; } = Core.Game.ResourceCfg.DefaultMaxPackageDepth;

    /// <summary>The folder picker; null: "Choose…" is hidden (the path can still be typed).</summary>
    public Services.IDialogService? Dialogs { get; init; }

    public bool CanChooseFolders => Dialogs is not null && ModsPath.Length > 0;

    /// <summary>From a library folder header's "Use as category folder…": the folder waiting for a row's "Use here".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingFolder), nameof(PendingText))]
    public partial string? PendingFolder { get; set; }

    public bool HasPendingFolder => PendingFolder is not null;

    public string PendingText => $"Which category is Mods\\{PendingFolder} for? Click “Use here” on its row.";

    partial void OnPendingFolderChanged(string? value)
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }
    }

    internal void UsePendingFolder(CategoryRowViewModel row)
    {
        if (PendingFolder is { } folder && row.CanHaveFolder)
        {
            row.Folder = folder;
            PendingFolder = null;
        }
    }

    // ---- the pop-ups the ⋯ menu opens: each edits a draft, and the row changes only on its confirm button ----

    /// <summary>The row the rename or folder pop-up is editing, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRenaming), nameof(IsEditingFolder), nameof(IsShowingPopup), nameof(EditTitle))]
    public partial CategoryRowViewModel? Editing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRenaming), nameof(IsEditingFolder), nameof(IsShowingPopup), nameof(EditTitle))]
    public partial bool EditsFolder { get; private set; }

    public bool IsRenaming => Editing is not null && !EditsFolder;

    public bool IsEditingFolder => Editing is not null && EditsFolder;

    /// <summary>Any pop-up is open: the scrim covers the list.</summary>
    public bool IsShowingPopup => Editing is not null || IsAddingNew || IsAskingDelete;

    public string EditTitle => Editing is not { } row ? ""
        : EditsFolder ? $"Folder for {row.Name.Trim()}"
        : $"Rename “{row.Name.Trim()}”";

    internal void OpenRename(CategoryRowViewModel row)
    {
        DraftName = row.Name;
        DraftShortName = row.ShortName;
        EditsFolder = false;
        Editing = row;
        RefreshDraft();
    }

    internal void OpenFolder(CategoryRowViewModel row)
    {
        if (!row.CanHaveFolder)
        {
            return;
        }

        DraftOwnFolder = row.HasOwnFolder || HasPendingFolder;
        DraftFolder = row.FolderOverride ?? PendingFolder ?? "";
        PickError = "";
        EditsFolder = true;
        Editing = row;
        RefreshDraft();
    }

    [RelayCommand]
    private void CloseEdit() => Editing = null;

    // -- rename --

    [ObservableProperty]
    public partial string DraftName { get; set; } = "";

    /// <summary>A category's short name, for templates with {Cat}. Subcategories have none.</summary>
    [ObservableProperty]
    public partial string DraftShortName { get; set; } = "";

    public bool DraftHasShortName => Editing?.IsCategory == true;

    public string DraftShortNamePlaceholder => Editing is not { } row ? "" : row.IsCustom ? DraftName.Trim() : row.DefaultShortName;

    public string DraftNameProblem { get; private set; } = "";

    public bool HasDraftNameProblem => DraftNameProblem.Length > 0;

    public string DraftShortNameProblem { get; private set; } = "";

    public bool HasDraftShortNameProblem => DraftShortNameProblem.Length > 0;

    /// <summary>"Folder name: CAS. Up to 846 files in Create-a-Sim move to CAS next time you organize."</summary>
    public string DraftNameInfo { get; private set; } = "";

    partial void OnDraftNameChanged(string value) => RefreshDraft();

    partial void OnDraftShortNameChanged(string value) => RefreshDraft();

    /// <summary>"Keep": the row takes the new names (saved with "Save changes").</summary>
    [RelayCommand(CanExecute = nameof(CanKeepRename))]
    private void KeepRename()
    {
        if (Editing is not { } row)
        {
            return;
        }

        row.Name = DraftName;
        if (row.IsCategory)
        {
            row.ShortName = DraftShortName;
        }

        Editing = null;
    }

    private bool CanKeepRename() => IsRenaming && !HasDraftNameProblem && !HasDraftShortNameProblem
        && (Editing is not { IsCustom: true } || DraftName.Trim().Length > 0);

    // -- own folder (Feature F) --

    /// <summary>"My own folder" is picked (else "Template decides").</summary>
    [ObservableProperty]
    public partial bool DraftOwnFolder { get; set; }

    [ObservableProperty]
    public partial string DraftFolder { get; set; } = "";

    /// <summary>"Pick a folder inside Mods." after a folder outside it was chosen.</summary>
    [ObservableProperty]
    public partial string PickError { get; private set; } = "";

    public string DraftFolderProblem { get; private set; } = "";

    public bool HasDraftFolderProblem => DraftFolderProblem.Length > 0;

    /// <summary>Where the files go with the choice: "Mods\CC Hair\{Creator}\…", or the template's folders.</summary>
    public string DraftFolderPreview { get; private set; } = "";

    partial void OnDraftOwnFolderChanged(bool value) => RefreshDraft();

    partial void OnDraftFolderChanged(string value)
    {
        PickError = "";
        RefreshDraft();
    }

    partial void OnPickErrorChanged(string value) => RefreshDraft();

    [RelayCommand]
    private void UseTemplateDraft() => DraftOwnFolder = false;

    [RelayCommand]
    private void UseOwnDraft() => DraftOwnFolder = true;

    /// <summary>"Use this folder": the row takes the choice (saved with "Save changes").</summary>
    [RelayCommand(CanExecute = nameof(CanUseFolder))]
    private void UseFolder()
    {
        if (Editing is not { } row)
        {
            return;
        }

        var folder = DraftOwnFolder ? DraftFolder.Trim() : "";
        if (folder.Length > 0 && string.Equals(folder, PendingFolder, StringComparison.OrdinalIgnoreCase))
        {
            PendingFolder = null; // "Use as category folder…" found its category
        }

        row.Folder = folder;
        Editing = null;
    }

    private bool CanUseFolder() => IsEditingFolder && !HasDraftFolderProblem && (!DraftOwnFolder || DraftFolder.Trim().Length > 0);

    /// <summary>"Choose…": a folder picker at Mods; the folder must be inside it (not Mods itself).</summary>
    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        if (Dialogs is null || ModsPath.Length == 0 || Editing is not { } row)
        {
            return;
        }

        var start = DraftFolder.Trim().Length > 0 ? Path.Combine(ModsPath, DraftFolder.Trim()) : ModsPath;
        var picked = await Dialogs.PickFolderAsync($"Folder for {row.Name}", start);
        if (picked is null)
        {
            return;
        }

        var relative = Path.GetRelativePath(ModsPath, picked);
        if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            PickError = "Pick a folder inside Mods (not Mods itself).";
            return;
        }

        DraftOwnFolder = true;
        DraftFolder = relative;
    }

    // The draft's problems, checked on the edited catalog with the draft in it: the same checks "Save changes" makes.
    private void RefreshDraft()
    {
        if (Editing is { } row && !EditsFolder)
        {
            var entry = Edited.EntryOf(row.Key) with
            {
                Name = row.NameOverrideFor(DraftName),
                ShortName = row.ShortNameOverrideFor(DraftShortName),
            };
            var trial = Edited.With(entry);
            DraftNameProblem = row.IsCustom && DraftName.Trim().Length == 0 ? "Give it a name." : trial.NameProblem(row.Key) ?? "";
            DraftShortNameProblem = row.IsCategory ? trial.ShortNameProblem(row.Key) ?? "" : "";
            DraftNameInfo = DraftNameProblem.Length > 0 ? "" : RenameInfo(row, trial);
        }
        else if (Editing is { } folderRow)
        {
            var folder = DraftOwnFolder && DraftFolder.Trim().Length > 0 ? DraftFolder.Trim() : null;
            var trial = Edited.With(Edited.EntryOf(folderRow.Key) with { Folder = folder });
            DraftFolderProblem = PickError.Length > 0 ? PickError
                : folder is null ? ""
                : trial.FolderProblem(folderRow.Key) ?? trial.FolderDepthProblem(folderRow.Key, MaxDepth) ?? "";
            DraftFolderPreview = FolderPreview(folderRow, trial, folder);
        }

        foreach (var name in (string[])[nameof(DraftNameProblem), nameof(HasDraftNameProblem), nameof(DraftShortNameProblem),
            nameof(HasDraftShortNameProblem), nameof(DraftNameInfo), nameof(DraftHasShortName), nameof(DraftShortNamePlaceholder),
            nameof(DraftFolderProblem), nameof(HasDraftFolderProblem), nameof(DraftFolderPreview)])
        {
            OnPropertyChanged(name);
        }

        KeepRenameCommand.NotifyCanExecuteChanged();
        UseFolderCommand.NotifyCanExecuteChanged();
    }

    private string RenameInfo(CategoryRowViewModel row, CategoryCatalog trial)
    {
        var folder = trial.FolderOf(row.Key);
        if (!_saved.Knows(row.Key) || string.Equals(_saved.FolderOf(row.Key), folder, StringComparison.OrdinalIgnoreCase))
        {
            return $"Folder name: {folder}.";
        }

        var before = _saved.FolderOf(row.Key);
        var count = _items.Count(i => Holds(row.Key, i) && InFolder(i, before) && MayMove(i));
        return count == 0 ? $"Folder name: {folder}."
            : $"Folder name: {folder}. {(count == 1 ? "1 file" : $"Up to {count.ToString("N0", CultureInfo.CurrentCulture)} files")} already in “{before}” will move to “{folder}” next time you organize.";
    }

    private static string FolderPreview(CategoryRowViewModel row, CategoryCatalog trial, string? folder)
    {
        var name = row.Name.Trim();
        if (folder is not null)
        {
            return $"{name} goes into Mods\\{folder.Replace('/', '\\')}, with creator folders inside when the template has them. Files already in it stay where they are.";
        }

        var top = trial.TopOf(row.Key);
        var path = trial.IsSubcategory(row.Key) ? $"{trial.FolderOf(top)}\\{trial.FolderOf(row.Key)}" : trial.FolderOf(row.Key);
        return $"The organize template decides, for example Mods\\{path}\\{{Creator}}.";
    }

    // ---- your own categories (Feature D) ----

    /// <summary>The "New category" pop-up is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingPopup))]
    public partial bool IsAddingNew { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewProblem), nameof(HasNewProblem), nameof(NewFolderText))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NewName { get; set; } = "";

    /// <summary>"Inside": a category of its own, or a subcategory of any category.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewProblem), nameof(HasNewProblem), nameof(NewFolderText), nameof(NewHasColor))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial ParentChoice? NewParent { get; set; }

    [ObservableProperty]
    public partial ColorChoice? NewColor { get; set; }

    /// <summary>What "Inside" offers: nothing, then every category in the screen's order.</summary>
    public IReadOnlyList<ParentChoice> ParentChoices { get; private set; } = [];

    public IReadOnlyList<ColorChoice> ColorChoices { get; } =
        [.. CategoryColors.All.Select(c => new ColorChoice(c, CategoryStyle.SwatchOf(c)))];

    /// <summary>Only a category of its own has a colour; a subcategory shows its parent's.</summary>
    public bool NewHasColor => NewParent?.Key is null;

    /// <summary>Why the typed name can't be used ("Another subcategory already uses…"), or "".</summary>
    public string NewProblem => NewName.Trim().Length == 0 ? "" : ProblemOf(WithNew(out var key), key);

    public bool HasNewProblem => NewProblem.Length > 0;

    /// <summary>"Folder: Mods\CAS\Long hair\{Creator}": where its files go with the usual template.</summary>
    public string NewFolderText
    {
        get
        {
            if (NewName.Trim().Length == 0)
            {
                return "";
            }

            var catalog = WithNew(out var key);
            var top = catalog.TopOf(key);
            return catalog.IsSubcategory(key)
                ? $"Folder: Mods\\{catalog.FolderOf(top)}\\{catalog.FolderOf(key)} · inside {catalog.FolderOf(top)}'s own folder if it has one"
                : $"Folder: Mods\\{catalog.FolderOf(key)}";
        }
    }

    [RelayCommand]
    private void AddNew() => OpenNew(null);

    /// <summary>The "New category" pop-up; from a row's "New subcategory…", with that category under "Inside".</summary>
    internal void OpenNew(CategoryRowViewModel? parent)
    {
        ParentChoices = [new ParentChoice(null, "Nothing (a category of its own)"),
            .. Rows.Where(r => r.IsCategory).Select(r => new ParentChoice(r.Key, r.Name.Trim().Length > 0 ? r.Name.Trim() : r.DefaultName))];
        OnPropertyChanged(nameof(ParentChoices));
        NewName = "";
        NewParent = ParentChoices.FirstOrDefault(p => p.Key == parent?.Key) ?? ParentChoices[0];
        NewColor = ColorChoices[Rows.Count(r => r.IsCustom && r.IsCategory) % ColorChoices.Count];
        IsAddingNew = true;
    }

    [RelayCommand]
    private void CancelNew() => IsAddingNew = false;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void Create()
    {
        var catalog = WithNew(out var key);
        _nextNewId--;
        var row = new CategoryRowViewModel(this, key, catalog, fileCount: 0);
        Rows.Add(row);
        IsAddingNew = false;
        Reorder(catalog);
        RowChanged();
    }

    private bool CanCreate() => NewName.Trim().Length > 0 && !HasNewProblem;

    // The edited catalog with the category being made: a new key, the name, where it goes and its colour.
    private CategoryCatalog WithNew(out CategoryKey key)
    {
        key = CategoryKey.Custom(_nextNewId);
        var parent = NewParent?.Key;
        return Edited.With(new CategoryEntry(key, NewName.Trim(), Parent: parent, Color: parent is null ? NewColor?.Family : null));
    }

    private static string ProblemOf(CategoryCatalog catalog, CategoryKey key) =>
        catalog.NameProblem(key) ?? catalog.ShortNameProblem(key) ?? "";

    // ---- deleting one of your own ----

    /// <summary>The category the "Delete …?" box asks about, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAskingDelete), nameof(DeleteTitle), nameof(DeleteText), nameof(IsShowingPopup))]
    public partial CategoryRowViewModel? DeleteCandidate { get; private set; }

    public bool IsAskingDelete => DeleteCandidate is not null;

    public string DeleteTitle => DeleteCandidate is { } row ? $"Delete “{row.Name.Trim()}”?" : "";

    /// <summary>"Its 38 files go back to what the app detected for them: Hair (35), Hats (3)."</summary>
    public string DeleteText
    {
        get
        {
            if (DeleteCandidate is not { } row)
            {
                return "";
            }

            var subs = Rows.Where(r => r.Parent == row.Key).ToList();
            var going = subs.Select(r => r.Key).Append(row.Key).ToHashSet();
            var files = _items.Where(i => i.AssignedKey is { } key && going.Contains(key)).ToList();
            var text = subs.Count == 0 ? ""
                : $"Its subcategories go with it: {string.Join(", ", subs.Select(s => s.Name.Trim()))}. ";
            if (files.Count == 0)
            {
                return text + "No files are in it.";
            }

            var detected = files.GroupBy(i => i.DetectedKey).OrderByDescending(g => g.Count())
                .Select(g => $"{_items[0].CategoryNames.Of(g.Key)} ({g.Count().ToString("N0", CultureInfo.CurrentCulture)})");
            var count = files.Count == 1 ? "Its 1 file goes" : $"Its {files.Count.ToString("N0", CultureInfo.CurrentCulture)} files go";
            return text + $"{count} back to what the app detected: {string.Join(", ", detected)}. Nothing moves now; next time you organize, "
                + (files.Count == 1 ? "it goes to that category's folder." : "they go to those categories' folders.");
        }
    }

    internal void AskDelete(CategoryRowViewModel row)
    {
        if (row.IsCustom)
        {
            DeleteCandidate = row;
        }
    }

    [RelayCommand]
    private void CancelDelete() => DeleteCandidate = null;

    /// <summary>Takes the category and its subcategories off the list; saving deletes them (and their files' choice).</summary>
    [RelayCommand]
    private void ConfirmDelete()
    {
        if (DeleteCandidate is not { } row)
        {
            return;
        }

        foreach (var gone in Rows.Where(r => r == row || r.Parent == row.Key).ToList())
        {
            Rows.Remove(gone);
        }

        DeleteCandidate = null;
        RowChanged();
    }

    // Keeps the rows in the catalog's order: a new subcategory goes under its category.
    private void Reorder(CategoryCatalog catalog)
    {
        var ordered = Rows.OrderBy(r => catalog.IndexOf(r.Key)).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var at = Rows.IndexOf(ordered[i]);
            if (at != i)
            {
                Rows.Move(at, i);
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        IsSaving = true;
        Error = "";
        CategoryCatalog saved;
        try
        {
            // The repository's save hands back the catalog with the new categories' real ids (they have negative ones until
            // then); the wizard keeps planning with it, so it must never hold the temporary ones.
            saved = await _save(Edited);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = $"The changes couldn't be saved: {e.Message}";
            IsSaving = false;
            return;
        }

        IsSaving = false;
        _result.TrySetResult(saved);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    // A folder deeper than Resource.cfg loads is refused here too: organize would cut it to a folder the user didn't pick.
    private bool CanSave() => !IsSaving && ChangeCount > 0 && Edited.IsValid
        && Rows.All(r => !r.CanHaveFolder || Edited.FolderDepthProblem(r.Key, MaxDepth) is null);

    [RelayCommand]
    private void Cancel()
    {
        if (IsSaving)
        {
            return;
        }

        _result.TrySetResult(null);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSearchChanged(string value)
    {
        var words = value.Trim();
        foreach (var row in Rows)
        {
            row.IsShown = words.Length == 0 || Matches(row, words)
                || row.IsCategory && Rows.Any(r => r.Parent == row.Key && Matches(r, words));
        }
    }

    internal void RowChanged()
    {
        if (_loading)
        {
            return;
        }

        Edited = new CategoryCatalog(Rows.Select(r =>
            new CategoryEntry(r.Key, r.NameOverride, r.ShortNameOverride, r.CanHaveFolder ? r.FolderOverride : null, r.Parent, r.ColorFamily)));
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        MoveNotice = Describe();
        OnPropertyChanged(nameof(MoveNotice));
        OnPropertyChanged(nameof(HasMoveNotice));
        OnPropertyChanged(nameof(ChangeCount));
        OnPropertyChanged(nameof(ChangesText));
        OnPropertyChanged(nameof(HasProblems));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private static bool Matches(CategoryRowViewModel row, string words) =>
        row.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase)
        || row.DefaultName.Contains(words, StringComparison.CurrentCultureIgnoreCase);

    // The files a row counts: the ones shown in it (what the user chose, else what was detected), a category's own
    // and its subcategories'.
    private static bool Holds(CategoryKey key, LibraryItem item) => item.Key == key || item.TopKey == key;

    /// <summary>
    /// "Next time you organize: up to 846 files already in “Create-a-Sim” move to “CAS”." Counts the files of each renamed
    /// category that sit in a folder with its old name: the ones an earlier organize put there.
    /// </summary>
    private string Describe()
    {
        if (!Edited.IsValid)
        {
            return "";
        }

        var moves = new List<string>();
        var renamed = 0;
        foreach (var row in Rows)
        {
            if (!_saved.Knows(row.Key))
            {
                continue; // a new category: nothing is in its folder yet
            }

            var (before, after) = (_saved.FolderOf(row.Key), Edited.FolderOf(row.Key));
            // Case only ("Hats" → "hats"): Windows folders ignore case, so organize leaves the folder as it is.
            if (string.Equals(before, after, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            renamed++;
            var count = _items.Count(i => Holds(row.Key, i) && InFolder(i, before) && MayMove(i));
            if (count > 0)
            {
                var files = count == 1 ? "1 file" : $"up to {count.ToString("N0", CultureInfo.CurrentCulture)} files";
                moves.Add($"{files} already in “{before}” move to “{after}”");
            }
        }

        foreach (var row in Rows)
        {
            if (Edited.OwnFolderOf(row.Key) is not { } own || string.Equals(own, _saved.OwnFolderOf(row.Key), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            renamed++;
            var count = _items.Count(i => Holds(row.Key, i) && !IsUnder(i, own) && MayMove(i));
            if (count > 0)
            {
                var files = count == 1 ? "1 file" : $"up to {count.ToString("N0", CultureInfo.CurrentCulture)} files";
                moves.Add($"{files} of “{row.Name}” go to Mods\\{own}");
            }
        }

        return renamed == 0 ? ""
            : moves.Count == 0 ? "Next time you organize, files go to the new folders. The preview shows each one before anything moves."
            : $"Next time you organize: {string.Join(", ", moves.Take(3))}{(moves.Count > 3 ? ", and more" : "")}. The preview shows each one before anything moves.";
    }

    // Locked files and script mods the game loads stay where they are (so does a loading script's package; the preview
    // is exact, this notice is an estimate).
    private static bool MayMove(LibraryItem item) =>
        !item.IsLocked && !(item.File.Kind == FileKind.Script && (item.File.Problems & FileProblems.ScriptTooDeep) == 0);

    private static bool IsUnder(LibraryItem item, string folder)
    {
        var current = item.Folder.Replace('/', '\\');
        return string.Equals(current, folder, StringComparison.OrdinalIgnoreCase)
            || current.StartsWith(folder + '\\', StringComparison.OrdinalIgnoreCase);
    }

    private static bool InFolder(LibraryItem item, string folder) =>
        item.Folder.Split('\\', '/').Contains(folder, StringComparer.OrdinalIgnoreCase);
}
