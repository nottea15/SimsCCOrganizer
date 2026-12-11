using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

/// <summary>A category the "Move to category…" picker offers.</summary>
public sealed record CategoryPickerItem(CategoryKey Key, string Path, Color Swatch, string CountText, IAsyncRelayCommand ChooseCommand);

/// <summary>
/// "Move 2 files to category…" (design/categories.html frame 3): like the creator picker, type to filter the
/// categories or name a new one ("+ New category “long”", a category of its own). Choosing changes no file: the
/// files show in that category at once and move to its folder the next time the user organizes.
/// </summary>
public sealed partial class CategoryPickerViewModel : ViewModelBase
{
    public const int MaxShown = 8;

    private readonly CategoryLabels _names;
    private readonly IReadOnlyDictionary<CategoryKey, int> _counts;
    private readonly Func<CategoryKey, Task> _choose;
    private readonly Func<string, Task> _create;

    /// <param name="names">The library's categories and their names.</param>
    /// <param name="files">The files being moved: the title counts them, and the note says which are locked.</param>
    /// <param name="all">Every file of the library, for each category's count.</param>
    /// <param name="choose">Puts the files in an existing category.</param>
    /// <param name="create">Makes a category of the user's own with the typed name and puts the files in it.</param>
    public CategoryPickerViewModel(
        CategoryLabels names, IReadOnlyList<LibraryItem> files, IReadOnlyList<LibraryItem> all, Func<CategoryKey, Task> choose, Func<string, Task> create)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(all);
        _names = names;
        _choose = choose;
        _create = create;
        _counts = all.GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.Count());
        Title = files.Count == 1 ? "Move to category" : $"Move {files.Count.ToString("N0", CultureInfo.CurrentCulture)} files to category";
        var locked = files.Count(f => f.IsLocked);
        Note = "Changes no file now: they move to the category's folder next time you organize."
            + (locked == 0 ? ""
                : locked == 1 ? " The locked file takes the category but stays where it is."
                : $" The {locked.ToString("N0", CultureInfo.CurrentCulture)} locked files take the category but stay where they are.");
        Refresh();
    }

    public string Title { get; }

    public string Note { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string SearchText { get; set; } = "";

    public IReadOnlyList<CategoryPickerItem> Matches { get; private set; } = [];

    public bool HasMatches => Matches.Count > 0;

    /// <summary>The typed name isn't a category yet, and can be one.</summary>
    public bool CanCreate { get; private set; }

    public string CreateText => $"New category “{SearchText.Trim()}”";

    /// <summary>Why the typed name can't be a new category ("Another category already uses…"), or null.</summary>
    public string? CreateProblem { get; private set; }

    public bool HasCreateProblem => CreateProblem is not null;

    partial void OnSearchTextChanged(string value) => Refresh();

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => _create(SearchText.Trim());

    /// <summary>Enter: the category with exactly that name, else a new one, else the first match.</summary>
    [RelayCommand]
    private Task SubmitAsync()
    {
        var typed = SearchText.Trim();
        if (Matches.FirstOrDefault(m => string.Equals(_names.Of(m.Key), typed, StringComparison.OrdinalIgnoreCase)) is { } exact)
        {
            return _choose(exact.Key);
        }

        return CanCreate ? _create(typed) : Matches.Count > 0 ? _choose(Matches[0].Key) : Task.CompletedTask;
    }

    private void Refresh()
    {
        var typed = SearchText.Trim();
        var catalog = _names.Catalog;
        Matches = [.. catalog.Keys
            .Select(k => (Key: k, Path: _names.Path(k)))
            .Where(c => typed.Length == 0 || c.Path.Contains(typed, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(c => typed.Length > 0 && _names.Of(c.Key).StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(c => typed.Length == 0 ? _counts.GetValueOrDefault(c.Key) : 0)
            .ThenBy(c => catalog.IndexOf(c.Key))
            .Take(MaxShown)
            .Select(c => new CategoryPickerItem(c.Key, c.Path, CategoryStyle.Swatch(c.Key, catalog), CountText(_counts.GetValueOrDefault(c.Key)),
                new AsyncRelayCommand(() => _choose(c.Key))))];

        // A new category of its own: its name must be one a category of its own can have.
        var isNew = typed.Length > 0 && catalog.Keys.All(k => !string.Equals(_names.Of(k), typed, StringComparison.OrdinalIgnoreCase));
        var trial = CategoryKey.Custom(-1);
        var withNew = catalog.With(new CategoryEntry(trial, typed));
        CreateProblem = isNew ? withNew.NameProblem(trial) ?? withNew.ShortNameProblem(trial) : null;
        CanCreate = isNew && CreateProblem is null;
        OnPropertyChanged(nameof(Matches));
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(CreateText));
        OnPropertyChanged(nameof(CreateProblem));
        OnPropertyChanged(nameof(HasCreateProblem));
    }

    private static string CountText(int files) => files switch
    {
        0 => "",
        _ => files.ToString("N0", CultureInfo.CurrentCulture),
    };
}
