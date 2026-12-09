using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SimsModManager.Core.Operations;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The History page (sidebar → History): every batch of file changes, newest first, with Undo on the ones that can
/// still be undone. The buttons raise <see cref="ActionRequested"/>; the shell runs them through the journal.
/// </summary>
public sealed partial class HistoryViewModel(TimeProvider time) : ViewModelBase
{
    public event EventHandler<HistoryRequest>? ActionRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<HistoryEntry> Entries { get; private set; } = [];

    public bool IsEmpty => Entries.Count == 0;

    public void Load(IReadOnlyList<OperationRecord> records)
    {
        var now = time.GetUtcNow();
        Entries = [.. records.Select(r => new HistoryEntry(
            r, Formatting.When(r.CreatedUtc, now, time.LocalTimeZone, CultureInfo.CurrentCulture),
            request => ActionRequested?.Invoke(this, request)))];
    }
}
