using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One row of the Categories screen (design/categories.html frame 1): a category or a subcategory, built-in or the
/// user's own (Feature D), with its name, short name (a category's) and own folder being edited. Nothing is saved until
/// the screen's "Save changes".
/// </summary>
public sealed partial class CategoryRowViewModel : ViewModelBase
{
    private readonly CategoriesViewModel _owner;

    internal CategoryRowViewModel(CategoriesViewModel owner, CategoryKey key, CategoryCatalog saved, int fileCount)
    {
        _owner = owner;
        Key = key;
        var entry = saved.EntryOf(key);
        Parent = saved.ParentOf(key);
        ColorFamily = key.IsCustom && Parent is null ? CategoryColors.Normalize(entry.Color) : null;
        DefaultName = key.IsCustom ? "" : CategoryLabels.Default.Of(key);
        DefaultShortName = key.IsCustom ? "" : FolderNames.ShortOf(key.Category);
        Swatch = CategoryStyle.Swatch(key, saved);
        FileCount = fileCount;
        Name = saved.NameOf(key) ?? DefaultName;
        ShortName = Parent is not null ? "" : saved.ShortNameOf(key) ?? DefaultShortName;
        Folder = saved.OwnFolderOf(key) ?? "";
    }

    public CategoryKey Key { get; }

    /// <summary>The category this row is a subcategory of, or null for a category.</summary>
    public CategoryKey? Parent { get; }

    /// <summary>One of the user's own: tagged "yours", and it can be deleted.</summary>
    public bool IsCustom => Key.IsCustom;

    /// <summary>A category of the user's own: its colour family. Null for built-in ones and subcategories.</summary>
    public string? ColorFamily { get; }

    public bool IsCategory => Parent is null;
    public bool IsSubcategory => Parent is not null;
    public Color Swatch { get; }
    public int FileCount { get; }
    public string FilesText => FileCount.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>The short name box's hint: a category of the user's own uses its name for {Cat} until it has one.</summary>
    public string ShortNamePlaceholder => IsCustom ? Name.Trim() : DefaultShortName;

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
    public string? NameOverride => NameOverrideFor(Name);

    public string? ShortNameOverride => ShortNameOverrideFor(ShortName);

    /// <summary>What <paramref name="typed"/> would save as the name (the rename pop-up checks it before it's kept).</summary>
    internal string? NameOverrideFor(string typed) => IsCustom ? typed.Trim() : Override(typed, DefaultName);

    internal string? ShortNameOverrideFor(string typed) => IsCategory ? Override(typed, DefaultShortName) : null;

    /// <summary>A built-in category the user renamed: "was …" and Reset show. (The user's own have no built-in name.)</summary>
    public bool IsRenamed => !IsCustom && (NameOverride is not null || ShortNameOverride is not null);

    /// <summary>Anything set on this row: Reset shows.</summary>
    public bool IsChanged => IsRenamed || HasOwnFolder;

    // ---- the ⋯ menu (design/categories.html: Rename, Folder…, a new subcategory, Reset, Delete) ----

    /// <summary>"Rename…": the name (and a category's short name) in a pop-up.</summary>
    [RelayCommand]
    private void Rename() => _owner.OpenRename(this);

    /// <summary>"New subcategory…": a category of the user's own inside this one. Built-in subcategories can't have any.</summary>
    [RelayCommand]
    private void AddSubcategory() => _owner.OpenNew(this);

    public bool CanAddSubcategory => IsCategory;

    /// <summary>"Delete…": the user's own only.</summary>
    [RelayCommand]
    private void Delete() => _owner.AskDelete(this);

    // ---- own folder (Feature F) ----

    /// <summary>The folder under Mods the user chose ("CC Hair"), or "": the template decides.</summary>
    [ObservableProperty]
    public partial string Folder { get; set; }

    public string? FolderOverride => string.IsNullOrWhiteSpace(Folder) ? null : Folder.Trim();

    /// <summary>Script mods have no folder choice: the ones that load stay where they are.</summary>
    public bool CanHaveFolder => Key != new CategoryKey(Core.Classification.Category.ScriptMod);

    public bool IsScriptMods => !CanHaveFolder;

    public bool HasOwnFolder => FolderOverride is not null;

    public string FolderText => FolderOverride is { } folder ? $"Mods\\{folder.Replace('/', '\\')}" : "Template decides";

    public string FolderProblem => _owner.Edited.FolderProblem(Key) ?? _owner.Edited.FolderDepthProblem(Key, _owner.MaxDepth) ?? "";

    public bool HasFolderProblem => FolderProblem.Length > 0;

    /// <summary>"Use here": the folder from a library header's "Use as category folder…" goes to this row.</summary>
    public bool CanUsePendingFolder => CanHaveFolder && _owner.HasPendingFolder;

    /// <summary>"Folder…": the template, or a folder of its own, in a pop-up.</summary>
    [RelayCommand]
    private void EditFolder() => _owner.OpenFolder(this);

    [RelayCommand]
    private void UsePendingFolder() => _owner.UsePendingFolder(this);

    partial void OnFolderChanged(string value)
    {
        OnPropertyChanged(nameof(FolderText));
        OnPropertyChanged(nameof(HasOwnFolder));
        _owner.RowChanged();
    }

    public string WasText => $"was {DefaultName}";

    /// <summary>"Folder: Build-Buy" when the folder name isn't the name as typed (a "/" became "-").</summary>
    public string FolderHint =>
        NameOverride is { } name && FolderNameSanitizer.Sanitize(name) is { } folder && folder != name.Trim() ? $"Folder: {folder}" : "";

    public bool HasFolderHint => FolderHint.Length > 0;

    public string NameProblem => _owner.Edited.NameProblem(Key) ?? "";
    public bool HasNameProblem => NameProblem.Length > 0;
    public string ShortNameProblem => IsCategory ? _owner.Edited.ShortNameProblem(Key) ?? "" : "";
    public bool HasShortNameProblem => ShortNameProblem.Length > 0;

    [RelayCommand]
    private void Reset()
    {
        Name = DefaultName;
        ShortName = IsCategory ? DefaultShortName : "";
        Folder = "";
    }

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(ShortNamePlaceholder));
        _owner.RowChanged();
    }

    partial void OnShortNameChanged(string value) => _owner.RowChanged();

    /// <summary>After any row changes: problems can appear or go away on other rows too (two rows with one name).</summary>
    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsRenamed));
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(FolderHint));
        OnPropertyChanged(nameof(HasFolderHint));
        OnPropertyChanged(nameof(NameProblem));
        OnPropertyChanged(nameof(HasNameProblem));
        OnPropertyChanged(nameof(ShortNameProblem));
        OnPropertyChanged(nameof(HasShortNameProblem));
        OnPropertyChanged(nameof(FolderProblem));
        OnPropertyChanged(nameof(HasFolderProblem));
        OnPropertyChanged(nameof(CanUsePendingFolder));
    }

    private static string? Override(string? typed, string builtIn) =>
        string.IsNullOrWhiteSpace(typed) || typed.Trim() == builtIn ? null : typed.Trim();
}
