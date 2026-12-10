using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Merging;
using SimsModManager.Core.Operations;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Merged page (sidebar → Merged, design/phase8.html 08d): the packages this app merged that are in Mods now,
/// with what went into each and Unmerge. Unmerge is raised as an event; the shell runs it through the journal.
/// </summary>
public sealed partial class MergedViewModel(TimeProvider time) : ViewModelBase
{
    public event EventHandler<ActiveMerge>? UnmergeRequested;

    public event EventHandler<OperationRecord>? UndoRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(SummaryText))]
    public partial IReadOnlyList<MergedRowViewModel> Rows { get; private set; } = [];

    public bool IsEmpty => Rows.Count == 0;

    public string SummaryText => Rows.Count == 0 ? ""
        : $"{(Rows.Count == 1 ? "1 package" : $"{Rows.Count:N0} packages")} · made from {Rows.Sum(r => r.Merge.Record.Files.Count):N0} files";

    /// <summary>What the last unmerge did, with Undo (which merges again).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice), nameof(NoticeText))]
    public partial OperationRecord? Notice { get; set; }

    public bool HasNotice => Notice is not null;
    public string NoticeText => Notice is { } notice ? $"{notice.Description} · Undo merges them again" : "";

    /// <param name="merges">The merges in the library now.</param>
    /// <param name="items">The library's items, by id (for the merged file's category).</param>
    /// <param name="creators">Each original's creator, by its root-relative path, when the index still knows it.</param>
    public void Load(IReadOnlyList<ActiveMerge> merges, IReadOnlyDictionary<long, LibraryItem> items, IReadOnlyDictionary<string, string?> creators) =>
        Rows = [.. merges.Select(m => new MergedRowViewModel(m, items.GetValueOrDefault(m.File.Id), creators, time.LocalTimeZone, row => UnmergeRequested?.Invoke(this, row.Merge)))];

    [RelayCommand]
    private void UndoNotice()
    {
        if (Notice is { } notice)
        {
            Notice = null;
            UndoRequested?.Invoke(this, notice);
        }
    }
}
