using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.App.Services;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Data;
using SimsModManager.Core.Duplicates;
using SimsModManager.Core.Files;
using SimsModManager.Core.Operations;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Duplicates page (sidebar → Duplicates, design/phase8.html 08a): exact copies, where a Keep rule picks the
/// copy that stays, and "same item, different version" groups, which stay undecided until the user picks. "Trash N
/// extra copies" raises <see cref="TrashRequested"/>; the shell runs it as one journal batch.
/// </summary>
public sealed partial class DuplicatesViewModel(IThumbnailCache thumbnails, TimeProvider time) : ViewModelBase, IDisposable
{
    // The user's decisions, by group key (its file ids), so they survive a reload of the page.
    private readonly Dictionary<string, Picked> _picked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _keepingAll = new(StringComparer.Ordinal);

    public event EventHandler<IReadOnlyList<DuplicateChoice>>? TrashRequested;

    public event EventHandler<OperationRecord>? UndoRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeepRuleText))]
    public partial KeepRule KeepRule { get; private set; } = KeepRule.OriginalName;

    public string KeepRuleText => RuleName(KeepRule);

    public bool IsOriginalName => KeepRule == KeepRule.OriginalName;
    public bool IsOrganizedFolder => KeepRule == KeepRule.OrganizedFolder;
    public bool IsNewest => KeepRule == KeepRule.Newest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExact), nameof(ExactCountText), nameof(IsEmpty))]
    public partial IReadOnlyList<DuplicateGroupViewModel> ExactGroups { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVersions), nameof(VersionCountText), nameof(IsEmpty))]
    public partial IReadOnlyList<DuplicateGroupViewModel> VersionGroups { get; private set; } = [];

    public bool HasExact => ExactGroups.Count > 0;
    public bool HasVersions => VersionGroups.Count > 0;
    public bool IsEmpty => !HasExact && !HasVersions;
    public string ExactCountText => Groups(ExactGroups.Count);
    public string VersionCountText => Groups(VersionGroups.Count);

    /// <summary>"5 groups · 11 files · 41.6 MB could be freed"</summary>
    [ObservableProperty]
    public partial string SummaryText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrashText))]
    [NotifyCanExecuteChangedFor(nameof(TrashCommand))]
    public partial int TrashCount { get; private set; }

    public string TrashText => TrashCount == 1 ? "Trash 1 extra copy" : $"Trash {TrashCount:N0} extra copies";

    /// <summary>The last trash batch started here, for the notice with Undo. Cleared by the shell once it's no longer the newest.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice), nameof(NoticeText))]
    public partial OperationRecord? Notice { get; set; }

    public bool HasNotice => Notice is not null;
    public string NoticeText => Notice is { } n ? $"{n.Description} · they're in the app trash, not deleted" : "";

    public static string RuleName(KeepRule rule) => rule switch
    {
        KeepRule.OrganizedFolder => "In the organized folder",
        KeepRule.Newest => "Newest",
        _ => "Original name",
    };

    /// <summary>The page is on screen. Thumbnails load only then: the page isn't virtualized, and a big library can
    /// have hundreds of duplicate files nobody looks at.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    partial void OnIsShownChanged(bool value) => LoadThumbnails();

    private void LoadThumbnails()
    {
        if (!IsShown)
        {
            return;
        }

        foreach (var card in ExactGroups.Concat(VersionGroups).SelectMany(g => g.Cards))
        {
            card.LoadThumbnail(thumbnails);
        }
    }

    /// <summary>The library's category names: "organized folder" means the folder organize uses now.</summary>
    internal CategoryCatalog Names { get; private set; } = CategoryCatalog.Default;

    /// <summary>The files the user put in a category (Feature D): their organized folder is that category's.</summary>
    internal IReadOnlyDictionary<long, CategoryKey> Assignments { get; private set; } = new Dictionary<long, CategoryKey>();

    public void Load(IReadOnlyList<DuplicateSet> sets, IReadOnlyDictionary<long, LibraryItem> items)
    {
        Names = items.Values.FirstOrDefault()?.CategoryNames.Catalog ?? CategoryCatalog.Default;
        Assignments = items.Values.Where(i => i.AssignedKey is not null).ToDictionary(i => i.Id, i => i.AssignedKey ?? default);
        var old = ExactGroups.Concat(VersionGroups).ToList();
        var groups = sets.Select(s => new DuplicateGroupViewModel(this, s, items, time.LocalTimeZone)).ToList();

        // Decisions for groups that are gone (resolved, or their files changed) are dropped.
        var keys = groups.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in _picked.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _picked.Remove(stale);
        }

        _keepingAll.IntersectWith(keys);

        ExactGroups = [.. groups.Where(g => !g.IsVersion)];
        VersionGroups = [.. groups.Where(g => g.IsVersion)];
        LoadThumbnails();

        foreach (var group in old)
        {
            group.Dispose();
        }

        var files = sets.Sum(s => s.Files.Count);
        var freed = Formatting.FileSize(sets.Sum(s => s.ReclaimableBytes), CultureInfo.CurrentCulture);
        SummaryText = sets.Count == 0 ? "" : $"{Groups(sets.Count)} · {files:N0} files · {freed} could be freed";
        GroupChanged();
    }

    [RelayCommand]
    private void SetKeepRule(KeepRule rule)
    {
        KeepRule = rule;
        OnPropertyChanged(nameof(IsOriginalName));
        OnPropertyChanged(nameof(IsOrganizedFolder));
        OnPropertyChanged(nameof(IsNewest));
        GroupChanged();
    }

    [RelayCommand(CanExecute = nameof(CanTrash))]
    private void Trash()
    {
        var choices = ExactGroups.Concat(VersionGroups).Select(g => g.Choice).OfType<DuplicateChoice>().ToList();
        if (choices.Count > 0)
        {
            TrashRequested?.Invoke(this, choices);
        }
    }

    private bool CanTrash() => TrashCount > 0;

    [RelayCommand]
    private void UndoNotice()
    {
        if (Notice is { } notice)
        {
            Notice = null;
            UndoRequested?.Invoke(this, notice);
        }
    }

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    internal void GroupChanged()
    {
        // Script sets first: a package's set then keeps the copy beside the script copy that stays, so a script mod
        // and its same-named package never end up in different folders.
        var all = ExactGroups.Concat(VersionGroups).ToList();
        var scripts = all.Where(g => g.Cards.Any(c => c.File.Kind == FileKind.Script)).ToList();
        foreach (var group in scripts)
        {
            group.Refresh(KeepRule, keptScripts: null);
        }

        var keptScripts = scripts.Select(g => g.Kept?.File).OfType<IndexedFile>().Select(DuplicateRanking.PairKey).ToHashSet(StringComparer.Ordinal);
        foreach (var group in all.Except(scripts))
        {
            group.Refresh(KeepRule, keptScripts);
        }

        TrashCount = ExactGroups.Concat(VersionGroups).Sum(g => g.TrashCount);
    }

    internal sealed record Picked(long FileId, bool ByNewest);

    internal Picked? PickedFor(string key) => _picked.GetValueOrDefault(key);

    internal void Remember(string key, long fileId, bool byNewest = false)
    {
        _picked[key] = new Picked(fileId, byNewest);
        _keepingAll.Remove(key);
    }

    internal void Forget(string key) => _picked.Remove(key);

    internal bool IsKeepingAll(string key) => _keepingAll.Contains(key);

    internal void SetKeepingAll(string key, bool on)
    {
        if (on)
        {
            _keepingAll.Add(key);
        }
        else
        {
            _keepingAll.Remove(key);
        }
    }

    private static string Groups(int count) => count == 1 ? "1 group" : $"{count:N0} groups";

    public void Dispose()
    {
        foreach (var group in ExactGroups.Concat(VersionGroups))
        {
            group.Dispose();
        }
    }
}
