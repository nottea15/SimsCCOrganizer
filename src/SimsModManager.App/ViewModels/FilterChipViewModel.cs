using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One header filter chip (design/ui-mockup.html: Category ▾, Creator ▾, Source ▾, Status ▾): a drop-down of tick boxes.
/// Ticks in one chip mean "any of these"; chips narrow each other and whatever the sidebar shows. "Category" with
/// nothing ticked filters nothing; "Category: Hair" or "Category: 3" says what it keeps.
/// </summary>
public sealed partial class FilterChipViewModel : ViewModelBase
{
    private readonly Action _changed;

    internal FilterChipViewModel(string title, Action changed, bool hasSearch = false)
    {
        Title = title;
        HasSearch = hasSearch;
        _changed = changed;
    }

    public string Title { get; }

    /// <summary>A long list (creators) gets a search box at the top of its drop-down.</summary>
    public bool HasSearch { get; }

    public IReadOnlyList<FilterOption> Options { get; private set; } = [];

    /// <summary>The keys ticked: what the library keeps.</summary>
    public IReadOnlySet<string> Checked { get; private set; } = new HashSet<string>(StringComparer.Ordinal);

    public bool IsActive => Checked.Count > 0;

    public string Text => Checked.Count switch
    {
        0 => Title,
        1 => $"{Title}: {Options.FirstOrDefault(o => o.IsChecked)?.Label ?? Checked.First()}",
        var n => $"{Title}: {n}",
    };

    public bool HasOptions => Options.Count > 0;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    /// <summary>New options (after a scan or a change): the ticks stay on the ones still there.</summary>
    internal void SetOptions(IEnumerable<(string Key, string Label, int Count, bool IsSub)> options)
    {
        var wasChecked = Checked;
        Options = [.. options.Select(o => new FilterOption(o.Key, o.Label, o.Count, wasChecked.Contains(o.Key), OnOptionChanged, o.IsSub))];
        Checked = Options.Where(o => o.IsChecked).Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        ApplySearch();
        OnPropertyChanged(nameof(Options));
        OnPropertyChanged(nameof(HasOptions));
        Announce();
    }

    /// <summary>"Clear": every tick off, one refilter.</summary>
    [RelayCommand(CanExecute = nameof(IsActive))]
    public void Clear()
    {
        Checked = new HashSet<string>(StringComparer.Ordinal);
        SetOptions([.. Options.Select(o => (o.Key, o.Label, o.Count, o.IsSub))]);
        _changed();
    }

    partial void OnSearchChanged(string value) => ApplySearch();

    private void ApplySearch()
    {
        var words = Search.Trim();
        foreach (var option in Options)
        {
            option.IsShown = words.Length == 0 || option.Label.Contains(words, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    private void OnOptionChanged()
    {
        Checked = Options.Where(o => o.IsChecked).Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        Announce();
        _changed();
    }

    private void Announce()
    {
        OnPropertyChanged(nameof(Checked));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Text));
        ClearCommand.NotifyCanExecuteChanged();
    }
}
