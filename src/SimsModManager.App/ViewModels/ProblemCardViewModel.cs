using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Problems;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One card on the Problems page (design/phase8.html 08b): what's wrong, what it means for the game, a few of the
/// files, and what to do. Cards whose fix moves files ask first: <see cref="IsConfirming"/> shows the moves and the
/// button that runs them as one batch.
/// </summary>
public sealed partial class ProblemCardViewModel : ViewModelBase
{
    public const int ExampleCount = 2;

    private readonly Action<ProblemCardViewModel> _primary;
    private readonly Action<ProblemCardViewModel>? _confirm;
    private readonly IReadOnlyList<ProblemExample> _allExamples;

    internal ProblemCardViewModel(
        ProblemCardKind kind, string title, int count, string description, IReadOnlyList<ProblemExample> examples,
        string primaryText, Action<ProblemCardViewModel> primary, FixPlan? fix = null, Action<ProblemCardViewModel>? confirm = null)
    {
        Kind = kind;
        Title = title;
        Count = count;
        Description = description;
        _allExamples = examples;
        PrimaryText = primaryText;
        _primary = primary;
        Fix = fix;
        _confirm = confirm;

        if (fix is { IsExecutable: false } broken)
        {
            // A plan that breaks an Organize rule is a bug; one with nothing to move means every target is taken.
            Note = broken.Violations is [var first, ..] ? $"Can't fix automatically: {first.Message}" : "Can't fix automatically: their names are taken where they'd go.";
        }
    }

    public ProblemCardKind Kind { get; }
    public string Title { get; }
    public int Count { get; }
    public string CountText => Kind == ProblemCardKind.Duplicates ? (Count == 1 ? "1 group" : $"{Count:N0} groups") : Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
    public string Description { get; }
    public FixPlan? Fix { get; }

    public bool IsDanger => Kind is ProblemCardKind.ScriptsTooDeep or ProblemCardKind.Damaged or ProblemCardKind.TrayInMods or ProblemCardKind.PackagesTooDeep;
    public bool IsAmber => Kind == ProblemCardKind.Conflicts;
    public bool IsGrey => !IsDanger && !IsAmber;

    public string Icon => Kind switch
    {
        ProblemCardKind.ScriptsTooDeep => "⚙",
        ProblemCardKind.Damaged => "⧗",
        ProblemCardKind.TrayInMods => "⌂",
        ProblemCardKind.PackagesTooDeep => "≡",
        ProblemCardKind.Conflicts => "⇄",
        ProblemCardKind.Archives => "▣",
        ProblemCardKind.Unreadable => "⊘",
        _ => "⧉",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Examples), nameof(MoreText), nameof(HasMore), nameof(ShowFilesText))]
    public partial bool ShowsAllFiles { get; private set; }

    public IReadOnlyList<ProblemExample> Examples => ShowsAllFiles ? _allExamples : [.. _allExamples.Take(ExampleCount)];
    public bool HasExamples => _allExamples.Count > 0;
    public bool HasMore => !ShowsAllFiles && _allExamples.Count > ExampleCount;
    public string MoreText => HasMore ? $"and {_allExamples.Count - ExampleCount:N0} more" + MoreSuffix : "";

    /// <summary>Added to "and 4 more" (what moves along with the files).</summary>
    public string MoreSuffix { get; init; } = "";

    public bool CanShowAllFiles => _allExamples.Count > ExampleCount;
    public string ShowFilesText => ShowsAllFiles ? "Hide files" : "Show files";

    public string PrimaryText { get; }

    /// <summary>The green button (a fix that moves files) rather than a quiet one.</summary>
    public bool IsPrimaryMain => Fix is not null;
    public bool IsPrimaryDanger => Kind == ProblemCardKind.Damaged;
    public bool IsPrimaryQuiet => !IsPrimaryMain && !IsPrimaryDanger;
    public bool CanRunPrimary => Fix is null || Fix.IsExecutable;

    /// <summary>A grey line next to the buttons ("re-download them…"), or why a fix can't run.</summary>
    public string Note { get; init; } = "";
    public bool HasNote => Note.Length > 0;

    /// <summary>Only on the conflicts card.</summary>
    public IReadOnlyList<ConflictRowViewModel> Conflicts { get; init; } = [];
    public bool HasConflicts => Conflicts.Count > 0;
    public bool HasPrimary => !HasConflicts;

    [ObservableProperty]
    public partial bool IsConfirming { get; private set; }

    public string ConfirmTitle => Kind switch
    {
        ProblemCardKind.ScriptsTooDeep => Count == 1 ? "Move 1 script mod up?" : $"Move {Count:N0} script mods up?",
        ProblemCardKind.PackagesTooDeep => Count == 1 ? "Move 1 package up?" : $"Move {Count:N0} packages up?",
        _ => Count == 1 ? "Move 1 tray file to Tray?" : $"Move {Count:N0} tray files to Tray?",
    };

    public string ConfirmText => Kind switch
    {
        ProblemCardKind.ScriptsTooDeep => $"Each goes up to the first folder inside Mods it's in, with its same-named package and any .cfg beside it: {FilesText}.",
        ProblemCardKind.PackagesTooDeep => $"Each goes up to the deepest folder the game still loads: {FilesText}.",
        _ => $"They go to the Tray folder, where the game's gallery finds them: {FilesText}.",
    };

    /// <summary>The first moves, as the page shows paths: inside Mods without the "Mods\" (Tray keeps its name).</summary>
    public IReadOnlyList<ProblemExample> ConfirmMoves => [.. (Fix?.Moves ?? []).Take(ExampleCount).Select(m => new ProblemExample(InMods(m.From), InMods(m.To)))];
    public string ConfirmMore => Fix is { } fix && fix.Moves.Count > ExampleCount ? $"and {fix.Moves.Count - ExampleCount:N0} more" : "";
    public bool HasConfirmMore => ConfirmMore.Length > 0;
    public string ConfirmButtonText => Fix?.Moves.Count == 1 ? "Move 1 file" : $"Move {Fix?.Moves.Count ?? 0:N0} files";

    private static string InMods(string rootRelative) =>
        rootRelative.StartsWith("Mods\\", StringComparison.OrdinalIgnoreCase) ? rootRelative[5..] : rootRelative;

    private string FilesText => Fix?.Moves.Count == 1 ? "1 file" : $"{Fix?.Moves.Count ?? 0:N0} files";

    [RelayCommand]
    private void Primary()
    {
        if (Fix is not null)
        {
            IsConfirming = Fix.IsExecutable;
            return;
        }

        _primary(this);
    }

    [RelayCommand]
    private void Confirm()
    {
        IsConfirming = false;
        _confirm?.Invoke(this);
    }

    [RelayCommand]
    private void Cancel() => IsConfirming = false;

    [RelayCommand]
    private void ToggleFiles() => ShowsAllFiles = !ShowsAllFiles;
}
