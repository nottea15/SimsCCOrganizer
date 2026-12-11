using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One row of the Categories screen (design/categories.html frame 1): a category or a Create-a-Sim subcategory, with its
/// name and (for a category) short name being edited. Nothing is saved until the screen's "Save changes".
/// </summary>
public sealed partial class CategoryRowViewModel : ViewModelBase
{
    private readonly CategoriesViewModel _owner;

    internal CategoryRowViewModel(CategoriesViewModel owner, CategoryKey key, CategoryCatalog saved, int fileCount)
    {
        _owner = owner;
        Key = key;
        DefaultName = CategoryLabels.Default.Of(key);
        DefaultShortName = FolderNames.ShortOf(key.Category);
        Swatch = CategoryStyle.Swatch(key.Category);
        FilesText = fileCount.ToString("N0", CultureInfo.CurrentCulture);
        Name = saved.NameOf(key) ?? DefaultName;
        ShortName = key.IsSubcategory ? "" : saved.ShortNameOf(key.Category) ?? DefaultShortName;
    }

    public CategoryKey Key { get; }
    public bool IsCategory => !Key.IsSubcategory;
    public bool IsSubcategory => Key.IsSubcategory;
    public Color Swatch { get; }
    public string FilesText { get; }

    /// <summary>The built-in label ("Create-a-Sim"), shown as "was …" and used when the box is emptied.</summary>
    public string DefaultName { get; }

    public string DefaultShortName { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string ShortName { get; set; }

    [ObservableProperty]
    public partial bool IsFocused { get; internal set; }

    /// <summary>Shown by the search: the row or one of its subcategories matches.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; internal set; } = true;

    /// <summary>The user's name, or null for the built-in one (also when they typed the built-in name, or nothing).</summary>
    public string? NameOverride => Override(Name, DefaultName);

    public string? ShortNameOverride => IsCategory ? Override(ShortName, DefaultShortName) : null;

    public bool IsRenamed => NameOverride is not null || ShortNameOverride is not null;

    public string WasText => $"was {DefaultName}";

    /// <summary>"Folder: Build-Buy" when the folder name isn't the name as typed (a "/" became "-").</summary>
    public string FolderHint =>
        NameOverride is { } name && FolderNameSanitizer.Sanitize(name) is { } folder && folder != name.Trim() ? $"Folder: {folder}" : "";

    public bool HasFolderHint => FolderHint.Length > 0;

    public string NameProblem => _owner.Edited.NameProblem(Key) ?? "";
    public bool HasNameProblem => NameProblem.Length > 0;
    public string ShortNameProblem => IsCategory ? _owner.Edited.ShortNameProblem(Key.Category) ?? "" : "";
    public bool HasShortNameProblem => ShortNameProblem.Length > 0;

    [RelayCommand]
    private void Reset()
    {
        Name = DefaultName;
        ShortName = IsCategory ? DefaultShortName : "";
    }

    partial void OnNameChanged(string value) => _owner.RowChanged();

    partial void OnShortNameChanged(string value) => _owner.RowChanged();

    /// <summary>After any row changes: problems can appear or go away on other rows too (two rows with one name).</summary>
    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsRenamed));
        OnPropertyChanged(nameof(FolderHint));
        OnPropertyChanged(nameof(HasFolderHint));
        OnPropertyChanged(nameof(NameProblem));
        OnPropertyChanged(nameof(HasNameProblem));
        OnPropertyChanged(nameof(ShortNameProblem));
        OnPropertyChanged(nameof(HasShortNameProblem));
    }

    private static string? Override(string? typed, string builtIn) =>
        string.IsNullOrWhiteSpace(typed) || typed.Trim() == builtIn ? null : typed.Trim();
}
