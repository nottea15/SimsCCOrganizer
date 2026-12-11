using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

public enum NavKind
{
    /// <summary>"All items", "Recently added".</summary>
    Plain,

    /// <summary>A category, with a color swatch; Create-a-Sim also has children.</summary>
    Category,

    /// <summary>A CAS subcategory, indented under Create-a-Sim.</summary>
    Subcategory,

    Creator,
    UnknownCreator,

    /// <summary>"Problems": red count badge.</summary>
    Warning,

    /// <summary>"Duplicates", "Disabled".</summary>
    Status,

    /// <summary>"Locked": a lock icon before the label.</summary>
    Locked,

    /// <summary>"History": opens a page instead of filtering the library, and has no count.</summary>
    Page,
}

/// <summary>One sidebar row. Selecting it shows its <see cref="Scope"/> in the library.</summary>
public sealed partial class NavEntry(NavKind kind, LibraryScope scope, string label, int count, NavEntry? parent = null) : ViewModelBase
{
    public NavKind Kind { get; } = kind;
    public LibraryScope Scope { get; } = scope;
    public string Label { get; } = label;

    /// <summary>Updated in place when a reload keeps the row (same kind, scope and label).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(IsWarning), nameof(ShowsCount))]
    public partial int Count { get; internal set; } = count;

    public NavEntry? Parent { get; } = parent;
    public string CountText => Count.ToString("N0", CultureInfo.CurrentCulture);

    public bool IsCategory => Kind == NavKind.Category;
    public bool IsChild => Kind == NavKind.Subcategory;
    public bool IsCreator => Kind is NavKind.Creator or NavKind.UnknownCreator;
    public bool IsUnknownCreator => Kind == NavKind.UnknownCreator;
    public bool IsLocked => Kind == NavKind.Locked;
    public bool IsWarning => Kind == NavKind.Warning && Count > 0;
    public bool ShowsCount => Kind != NavKind.Page && !IsWarning;

    /// <summary>Category swatch color.</summary>
    public Color Swatch { get; internal set; }

    public string Initials => IsUnknownCreator ? "?" : Labels.Initials(Label);
    public Color AvatarColor => IsUnknownCreator ? Labels.UnknownCreatorColor : Labels.AvatarColor(Scope.CreatorKey ?? "");

    [ObservableProperty]
    public partial bool IsActive { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpanderGlyph))]
    public partial bool IsExpanded { get; internal set; } = true;

    public bool HasChildren { get; internal set; }

    /// <summary>▼ / ▶ for a category with children; nothing otherwise (the space keeps labels aligned).</summary>
    public string ExpanderGlyph => !HasChildren ? "" : IsExpanded ? "▾" : "▸";

    /// <summary>Children hide when their parent is collapsed.</summary>
    public bool IsVisible => Parent?.IsExpanded ?? true;

    internal void ParentToggled() => OnPropertyChanged(nameof(IsVisible));

    // Set by the sidebar. The row carries its own commands so the same template works in the sidebar and in the
    // filter chips' drop-downs, which live in popups outside the sidebar.
    internal Action<NavEntry>? OnSelect { get; set; }

    internal Action<NavEntry>? OnToggle { get; set; }

    [RelayCommand]
    private void Select() => OnSelect?.Invoke(this);

    [RelayCommand]
    private void Toggle() => OnToggle?.Invoke(this);

    internal Action<NavEntry>? OnEdit { get; set; }

    /// <summary>The category a category or subcategory row stands for, or null for every other row.</summary>
    public CategoryKey? EditKey => Kind switch
    {
        NavKind.Category when Scope.Category is { } category => new CategoryKey(category),
        NavKind.Subcategory when Scope.Category is { } category => new CategoryKey(category, Scope.Subcategory),
        _ => null,
    };

    /// <summary>The pencil on hover: categories that can be renamed (design/categories.html frame 3).</summary>
    public bool CanEdit => EditKey is { } key && CategoryCatalog.IsRenamable(key);

    [RelayCommand]
    private void Edit() => OnEdit?.Invoke(this);
}
