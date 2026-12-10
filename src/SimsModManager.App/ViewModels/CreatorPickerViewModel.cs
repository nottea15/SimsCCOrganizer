using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Creators;

namespace SimsModManager.App.ViewModels;

/// <summary>An existing creator offered by the picker.</summary>
public sealed record PickerItem(string Name, string Initials, Color AvatarColor, string CountText, IAsyncRelayCommand ChooseCommand);

/// <summary>
/// The review's one creator picker ("Move 3 files to", "Merge velvetcc into"): type to filter the creators, or
/// name a new one ("+ New creator “Bella”"). Choosing hands the name to the action that opened it.
/// </summary>
public sealed partial class CreatorPickerViewModel : ViewModelBase
{
    /// <summary>The picker lists at most this many creators; typing narrows them.</summary>
    public const int MaxShown = 8;

    private readonly IReadOnlyList<(string Name, int Files)> _creators;
    private readonly Func<string, Task> _choose;

    public CreatorPickerViewModel(string title, string note, IReadOnlyList<(string Name, int Files)> creators, Func<string, Task> choose)
    {
        Title = title;
        Note = note;
        _creators = creators;
        _choose = choose;
        Refresh();
    }

    public string Title { get; }

    /// <summary>What choosing will do, under the list.</summary>
    public string Note { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string SearchText { get; set; } = "";

    public IReadOnlyList<PickerItem> Matches { get; private set; } = [];
    public bool HasMatches => Matches.Count > 0;

    /// <summary>The typed name isn't a creator yet: offer to make it one.</summary>
    public bool CanCreate { get; private set; }
    public string CreateText => $"New creator “{SearchText.Trim()}”";

    partial void OnSearchTextChanged(string value) => Refresh();

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => _choose(SearchText.Trim());

    /// <summary>Enter in the search box: the creator with exactly that name, else a new one, else the first match.</summary>
    [RelayCommand]
    private Task SubmitAsync()
    {
        var typed = SearchText.Trim();
        if (Matches.FirstOrDefault(m => CreatorNames.KeyOf(m.Name) == CreatorNames.KeyOf(typed)) is { } exact)
        {
            return _choose(exact.Name);
        }

        return CanCreate ? _choose(typed) : Matches.Count > 0 ? _choose(Matches[0].Name) : Task.CompletedTask;
    }

    private void Refresh()
    {
        var typed = SearchText.Trim();
        Matches = [.. _creators
            .Where(c => typed.Length == 0 || c.Name.Contains(typed, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(c => typed.Length > 0 && c.Name.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(c => c.Files)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxShown)
            .Select(c => new PickerItem(c.Name, Labels.Initials(c.Name), Labels.AvatarColor(CreatorNames.KeyOf(c.Name)), CountText(c.Files),
                new AsyncRelayCommand(() => _choose(c.Name))))];
        CanCreate = typed.Length > 0 && _creators.All(c => CreatorNames.KeyOf(c.Name) != CreatorNames.KeyOf(typed));
        OnPropertyChanged(nameof(Matches));
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(CreateText));
    }

    private static string CountText(int files) => files switch
    {
        0 => "no files yet",
        1 => "1 file",
        _ => $"{files.ToString("N0", CultureInfo.CurrentCulture)} files",
    };
}
