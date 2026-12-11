using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Duplicates;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One group on the Duplicates screen: its copies side by side and which one stays. An exact copy follows the
/// screen's Keep rule unless the user picked another or chose to keep them all; a different version stays undecided
/// until the user picks (or clicks "Keep newest").
/// </summary>
public sealed partial class DuplicateGroupViewModel : ViewModelBase, IDisposable
{
    private readonly DuplicatesViewModel _owner;

    internal DuplicateGroupViewModel(DuplicatesViewModel owner, DuplicateSet set, IReadOnlyDictionary<long, LibraryItem> items, TimeZoneInfo zone)
    {
        _owner = owner;
        Set = set;
        Key = string.Join(',', set.Files.Select(f => f.Id).Order());

        var first = items.GetValueOrDefault(set.Files[0].Id);
        Title = first?.DisplayName ?? Path.GetFileNameWithoutExtension(set.Files[0].RelativePath);
        Tag = first?.Tag ?? Labels.TagName(set.Files[0].Classification);
        Style = CategoryStyle.For(set.Files[0].Classification.Category);

        var creator = set.Files.Select(f => items.GetValueOrDefault(f.Id)?.Creator?.Name).FirstOrDefault(n => n is not null) ?? "Unknown creator";
        var culture = CultureInfo.CurrentCulture;
        Subtitle = IsVersion
            ? $"{creator} · same resources · contents differ"
            : $"{creator} · identical · {Formatting.FileSize(set.Files[0].SizeBytes, culture)} each" + (set.Files.Count > 2 ? $" · {set.Files.Count} copies" : "");

        var newest = set.Files.Max(f => f.LastWriteUtc);
        var oneNewest = set.Files.Count(f => f.LastWriteUtc == newest) == 1;
        Cards = [.. set.Files.Select(f => new DuplicateCardViewModel(
            this, f, items.GetValueOrDefault(f.Id), IsVersion && oneNewest && f.LastWriteUtc == newest, zone))];
    }

    public DuplicateSet Set { get; }

    /// <summary>The files' ids: how the user's decisions find the group again after a reload.</summary>
    public string Key { get; }

    public bool IsVersion => Set.Kind == DuplicateKind.OtherVersion;
    public string Title { get; }
    public string Tag { get; }
    public CategoryStyle Style { get; }
    public string Subtitle { get; }
    public IReadOnlyList<DuplicateCardViewModel> Cards { get; }

    /// <summary>The file that stays, or null: every copy stays (exact copies the user keeps), or a version is undecided.</summary>
    public DuplicateCardViewModel? Kept { get; private set; }

    /// <summary>Exact copies only: "Keep both / Keep all" was clicked.</summary>
    public bool IsKeepingAll => _owner.IsKeepingAll(Key);

    /// <summary>A version group the user (or "Keep newest") decided.</summary>
    public bool IsDecided => IsVersion && Kept is not null;

    public bool ShowKeepNewest => IsVersion && !IsDecided;
    public bool ShowExactLink => !IsVersion;

    public string ExactLinkText => IsKeepingAll ? "Remove extras" : Cards.Count == 2 ? "Keep both" : "Keep all";

    /// <summary>How many of its files the next "Trash" moves.</summary>
    public int TrashCount => Cards.Count(c => c.IsTrash);

    /// <summary>What to tell the planner, or null when nothing in this group goes.</summary>
    public DuplicateChoice? Choice => Kept is { } kept && TrashCount > 0 ? new DuplicateChoice(Set, kept.File) : null;

    internal void Pick(DuplicateCardViewModel card)
    {
        _owner.Remember(Key, card.File.Id);
        _owner.GroupChanged();
    }

    [RelayCommand]
    private void ToggleKeepAll()
    {
        _owner.SetKeepingAll(Key, !IsKeepingAll);
        _owner.GroupChanged();
    }

    [RelayCommand]
    private void KeepNewest()
    {
        var newest = DuplicateRanking.Newest([.. Cards.Select(c => c.File)]);
        _owner.Remember(Key, newest.Id, byNewest: true);
        _owner.GroupChanged();
    }

    [RelayCommand]
    private void Undecide()
    {
        _owner.Forget(Key);
        _owner.GroupChanged();
    }

    /// <summary>Works out which card stays, from the user's choices and the Keep rule, and shows it on every card.</summary>
    internal void Refresh(KeepRule rule, IReadOnlySet<string>? keptScripts)
    {
        var picked = _owner.PickedFor(Key);
        var pickedCard = Cards.FirstOrDefault(c => c.File.Id == picked?.FileId);

        if (!IsVersion && IsKeepingAll)
        {
            Kept = null;
            foreach (var card in Cards)
            {
                card.Show(DuplicateCardState.Keep, "you keep every copy");
            }
        }
        else if (IsVersion && pickedCard is null)
        {
            Kept = null;
            foreach (var card in Cards)
            {
                card.Show(DuplicateCardState.Undecided, "");
            }
        }
        else
        {
            Kept = pickedCard ?? Cards.First(c => c.File.Id == DuplicateRanking.Pick([.. Cards.Select(c => c.File)], rule, keptScripts, _owner.Names, _owner.Assignments).Id);
            var why = pickedCard is null ? RuleReason(Kept, rule, _owner.Names) : picked?.ByNewest == true ? "newest" : "picked by you";
            foreach (var card in Cards)
            {
                card.Show(card == Kept ? DuplicateCardState.Keep : DuplicateCardState.Trash, card == Kept ? why : "");
            }
        }

        OnPropertyChanged(nameof(Kept));
        OnPropertyChanged(nameof(IsKeepingAll));
        OnPropertyChanged(nameof(IsDecided));
        OnPropertyChanged(nameof(ShowKeepNewest));
        OnPropertyChanged(nameof(ExactLinkText));
        OnPropertyChanged(nameof(TrashCount));
    }

    private static string RuleReason(DuplicateCardViewModel kept, KeepRule rule, CategoryCatalog names)
    {
        var reasons = new List<string>();
        if (rule == KeepRule.Newest)
        {
            reasons.Add("newest");
        }

        if (!DuplicateRanking.IsCopyName(kept.File.RelativePath))
        {
            reasons.Add("original name");
        }

        if (DuplicateRanking.IsOrganized(kept.File, names, kept.Item?.AssignedKey))
        {
            reasons.Add("organized folder");
        }

        return string.Join(" · ", reasons);
    }

    public void Dispose()
    {
        foreach (var card in Cards)
        {
            card.Dispose();
        }
    }
}
