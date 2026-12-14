using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Creators;

namespace SimsModManager.App.ViewModels;

/// <summary>An existing creator offered by the picker.</summary>
public sealed record PickerItem(string Name, string Initials, Color AvatarColor, string CountText, IAsyncRelayCommand ChooseCommand);

/// <summary>What the picker can offer besides the full list: who the detector suggests, and who already has files nearby.</summary>
public sealed record PickerContext(string? Suggested, string? SuggestedNote, IReadOnlyList<(string Name, int Files)> Nearby)
{
    public static PickerContext None { get; } = new(null, null, []);
}

/// <summary>
/// The review's one creator picker, the same everywhere ("Move 3 files to", "Move group PC_* to", "Merge velvetcc
/// into"). With nothing typed it shows, in this order: the detector's suggestion, the creators that already have
/// files in the same folders, the other creators, "Unknown creator" (for files), and "+ New creator" once a new
/// name is typed. For a group it can also save a rule ("future PC_* files go here too"). Choosing hands the name to
/// the action that opened it.
/// </summary>
public sealed partial class CreatorPickerViewModel : ViewModelBase
{
    /// <summary>The picker lists at most this many creators; typing narrows them.</summary>
    public const int MaxShown = 8;

    /// <summary>"Already in this folder" lists at most this many creators.</summary>
    public const int MaxNearby = 3;

    private readonly IReadOnlyList<(string Name, int Files)> _creators;
    private readonly Func<string, Task> _choose;
    private readonly PickerContext _context;

    public CreatorPickerViewModel(string title, string note, IReadOnlyList<(string Name, int Files)> creators, Func<string, Task> choose,
        PickerContext? context = null, Func<Task>? toUnknown = null, string? ruleText = null)
    {
        Title = title;
        Note = note;
        _creators = creators;
        _choose = choose;
        _context = context ?? PickerContext.None;
        UnknownCommand = toUnknown is null ? null : new AsyncRelayCommand(toUnknown);
        RuleText = ruleText;
        MakeRule = ruleText is not null;
        Refresh();
    }

    public string Title { get; }

    /// <summary>What choosing will do, under the list.</summary>
    public string Note { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string SearchText { get; set; } = "";

    /// <summary>The detector's suggestion, first; shown while nothing is typed.</summary>
    public IReadOnlyList<PickerItem> Suggested { get; private set; } = [];
    public bool HasSuggested => Suggested.Count > 0;

    /// <summary>Creators with files in the same folders ("Already in this folder"); shown while nothing is typed.</summary>
    public IReadOnlyList<PickerItem> Nearby { get; private set; } = [];
    public bool HasNearby => Nearby.Count > 0;

    public IReadOnlyList<PickerItem> Matches { get; private set; } = [];
    public bool HasMatches => Matches.Count > 0;

    /// <summary>"Unknown creator": takes the files away from their creator. Only offered for files.</summary>
    public IAsyncRelayCommand? UnknownCommand { get; }
    public bool ShowUnknown { get; private set; }

    /// <summary>The typed name isn't a creator yet: offer to make it one.</summary>
    public bool CanCreate { get; private set; }
    public string CreateText => $"New creator “{SearchText.Trim()}”";

    /// <summary>"Make a rule: future PC_* files go here too", for a group that a rule can claim; null otherwise.</summary>
    public string? RuleText { get; }
    public bool HasRule => RuleText is not null;

    /// <summary>The rule box is ticked: the move is saved as a rule, not only for these files.</summary>
    [ObservableProperty]
    public partial bool MakeRule { get; set; }

    partial void OnSearchTextChanged(string value) => Refresh();

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => _choose(SearchText.Trim());

    /// <summary>Enter in the search box: the creator with exactly that name, else a new one, else the first shown.</summary>
    [RelayCommand]
    private Task SubmitAsync()
    {
        var typed = SearchText.Trim();
        if (Matches.FirstOrDefault(m => CreatorNames.KeyOf(m.Name) == CreatorNames.KeyOf(typed)) is { } exact)
        {
            return _choose(exact.Name);
        }

        if (CanCreate)
        {
            return _choose(typed);
        }

        var first = Suggested.Concat(Nearby).Concat(Matches).FirstOrDefault();
        return first is null ? Task.CompletedTask : _choose(first.Name);
    }

    private void Refresh()
    {
        var typed = SearchText.Trim();
        var counts = _creators.GroupBy(c => CreatorNames.KeyOf(c.Name), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Files, StringComparer.Ordinal);
        var shownKeys = new HashSet<string>(StringComparer.Ordinal);

        if (typed.Length == 0)
        {
            Suggested = _context.Suggested is { } suggested && shownKeys.Add(CreatorNames.KeyOf(suggested))
                ? [Item(suggested, _context.SuggestedNote ?? "suggested")]
                : [];
            Nearby = [.. _context.Nearby
                .Where(n => shownKeys.Add(CreatorNames.KeyOf(n.Name)))
                .Take(MaxNearby)
                .Select(n => Item(n.Name, n.Files == 1 ? "1 file here" : $"{n.Files.ToString("N0", CultureInfo.CurrentCulture)} files here"))];
        }
        else
        {
            Suggested = [];
            Nearby = [];
        }

        Matches = [.. _creators
            .Where(c => typed.Length == 0 || c.Name.Contains(typed, StringComparison.CurrentCultureIgnoreCase))
            .Where(c => !shownKeys.Contains(CreatorNames.KeyOf(c.Name)))
            .OrderByDescending(c => typed.Length > 0 && c.Name.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(c => c.Files)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxShown)
            .Select(c => Item(c.Name, CountText(counts.GetValueOrDefault(CreatorNames.KeyOf(c.Name)))))];
        CanCreate = typed.Length > 0 && _creators.All(c => CreatorNames.KeyOf(c.Name) != CreatorNames.KeyOf(typed));
        ShowUnknown = UnknownCommand is not null
            && (typed.Length == 0 || "Unknown creator".Contains(typed, StringComparison.CurrentCultureIgnoreCase));
        OnPropertyChanged(nameof(Suggested));
        OnPropertyChanged(nameof(HasSuggested));
        OnPropertyChanged(nameof(Nearby));
        OnPropertyChanged(nameof(HasNearby));
        OnPropertyChanged(nameof(Matches));
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(ShowUnknown));
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(CreateText));
    }

    private PickerItem Item(string name, string countText) =>
        new(name, Labels.Initials(name), Labels.AvatarColor(CreatorNames.KeyOf(name)), countText, new AsyncRelayCommand(() => _choose(name)));

    private static string CountText(int files) => files switch
    {
        0 => "no files yet",
        1 => "1 file",
        _ => $"{files.ToString("N0", CultureInfo.CurrentCulture)} files",
    };
}
