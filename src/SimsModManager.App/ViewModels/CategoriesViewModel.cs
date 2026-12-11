using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Categories screen (design/categories.html, Feature C): rename categories and subcategories, and set a category's
/// short name for <c>{Cat}</c> templates. Edits stay here until "Save changes", which saves them all in one go; Cancel
/// drops them. Saving changes no files: they move to the new folders the next time the user organizes. Shown as the
/// shell's overlay, or over the organize wizard ("Names and folders…").
/// </summary>
public sealed partial class CategoriesViewModel : ViewModelBase
{
    private readonly CategoryCatalog _saved;
    private readonly IReadOnlyList<LibraryItem> _items;
    private readonly Func<CategoryCatalog, Task> _save;
    private readonly TaskCompletionSource<CategoryCatalog?> _result = new();
    private readonly bool _loading;

    public CategoriesViewModel(CategoryCatalog saved, IReadOnlyList<LibraryItem> items, Func<CategoryCatalog, Task> save, CategoryKey? focus = null)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(items);
        _saved = saved;
        _items = items;
        _save = save ?? throw new ArgumentNullException(nameof(save));
        Edited = saved;

        _loading = true;
        Rows = [.. CategoryCatalog.Renamable.Select(key => new CategoryRowViewModel(this, key, saved, items.Count(i => Holds(key, i))))];
        _loading = false;
        if (focus is { } key && Rows.FirstOrDefault(r => r.Key == key) is { } row)
        {
            row.IsFocused = true;
            Focused = row;
        }

        RowChanged();
    }

    public IReadOnlyList<CategoryRowViewModel> Rows { get; }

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

    public int ChangeCount => Rows.Count(r => (r.NameOverride, r.ShortNameOverride) != (_saved.NameOf(r.Key), r.IsCategory ? _saved.ShortNameOf(r.Key.Category) : null));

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

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        IsSaving = true;
        Error = "";
        try
        {
            await _save(Edited);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = $"The names couldn't be saved: {e.Message}";
            IsSaving = false;
            return;
        }

        IsSaving = false;
        _result.TrySetResult(Edited);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private bool CanSave() => !IsSaving && ChangeCount > 0 && Edited.IsValid;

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
                || row.IsCategory && Rows.Any(r => r.IsSubcategory && r.Key.Category == row.Key.Category && Matches(r, words));
        }
    }

    internal void RowChanged()
    {
        if (_loading)
        {
            return;
        }

        Edited = new CategoryCatalog(Rows.Select(r => new CategoryName(r.Key, r.NameOverride, r.ShortNameOverride)));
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

    private static bool Holds(CategoryKey key, LibraryItem item) =>
        item.File.Classification.Category == key.Category
        && (key.Subcategory is not { } sub || (item.File.Classification.CasSubcategory ?? CasSubcategory.Other) == sub);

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
            var (before, after) = (FolderOf(_saved, row.Key), FolderOf(Edited, row.Key));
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

        return renamed == 0 ? ""
            : moves.Count == 0 ? "Next time you organize, files go to the new folders. The preview shows each one before anything moves."
            : $"Next time you organize: {string.Join(", ", moves.Take(3))}{(moves.Count > 3 ? ", and more" : "")}. The preview shows each one before anything moves.";
    }

    private static string FolderOf(CategoryCatalog catalog, CategoryKey key) =>
        key.Subcategory is { } sub ? catalog.FolderOf(sub) : catalog.FolderOf(key.Category);

    // Locked files and script mods the game loads stay where they are (so does a loading script's package; the preview
    // is exact, this notice is an estimate).
    private static bool MayMove(LibraryItem item) =>
        !item.IsLocked && !(item.File.Kind == FileKind.Script && (item.File.Problems & FileProblems.ScriptTooDeep) == 0);

    private static bool InFolder(LibraryItem item, string folder) =>
        item.Folder.Split('\\', '/').Contains(folder, StringComparer.OrdinalIgnoreCase);
}
