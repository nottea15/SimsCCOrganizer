using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.App.Services;
using SimsModManager.Core.Data;
using SimsModManager.Core.Problems;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Problems page (sidebar → Problems, design/phase8.html 08b): one card per kind of problem, with what it means
/// for the game and a fix where there is a safe one. Fixes are raised as events; the shell runs them through the
/// journal, so each is one batch with Undo.
/// </summary>
public sealed partial class ProblemsViewModel(ISystemShell system, TimeProvider time) : ViewModelBase
{
    /// <summary>How many conflict rows the card lists before "and N more".</summary>
    public const int ConflictRows = 5;

    private IReadOnlyList<LibraryItem> _items = [];

    public event EventHandler<FixPlan>? FixConfirmed;

    public event EventHandler<IReadOnlyList<IndexedFile>>? TrashDamagedRequested;

    public event EventHandler<IndexedFile>? DisableRequested;

    public event EventHandler<ConflictGroup>? DismissConflictRequested;

    public event EventHandler? RescanRequested;

    public event EventHandler? OpenDuplicatesRequested;

    public event EventHandler<ProblemNotice>? UndoRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(Rows))]
    public partial IReadOnlyList<ProblemCardViewModel> Cards { get; private set; } = [];

    public IReadOnlyList<ProblemCardRow> Rows => [.. Cards.Chunk(2).Select(pair => new ProblemCardRow(pair))];

    public bool IsEmpty => Cards.Count == 0;

    /// <summary>"6 kinds · 23 files · from the last scan, today 14:08"</summary>
    [ObservableProperty]
    public partial string SummaryText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice), nameof(NoticeText))]
    public partial ProblemNotice? Notice { get; set; }

    public bool HasNotice => Notice is not null;
    public string NoticeText => Notice?.Text ?? "";

    public void Load(ProblemsSnapshot snapshot)
    {
        _items = snapshot.Items;
        var byId = snapshot.Items.ToDictionary(i => i.Id);
        var cards = new List<ProblemCardViewModel>();
        var live = snapshot.Items.Where(i => !i.IsDisabled).ToList();

        List<LibraryItem> With(FileProblems flag) => [.. live.Where(i => (i.File.Problems & flag) != 0)];

        var scripts = With(FileProblems.ScriptTooDeep);
        if (scripts.Count > 0)
        {
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.ScriptsTooDeep, "Script mods too deep", scripts.Count,
                $"The game only loads .ts4script files at most one folder inside Mods. {Them(scripts.Count, "This one doesn't", "These {0} don't")} run at all.",
                MoveExamples(snapshot.ScriptsUp, scripts, ".ts4script"), "Fix all · move up", _ => { }, snapshot.ScriptsUp, ConfirmFix)
            {
                MoreSuffix = " · its same-named .package and settings files (.cfg) beside it go along",
            });
        }

        if (snapshot.Damaged.Count > 0)
        {
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.Damaged, "Damaged or empty packages", snapshot.Damaged.Count,
                "They can't be read as a Sims 4 package (a cut-off download?) or are 0 bytes. The game skips them, and a damaged one can stall loading.",
                [.. snapshot.Damaged.Select(f => new ProblemExample(f.RelativePath + ((f.Problems & FileProblems.EmptyFile) != 0 ? " · 0 bytes" : " · damaged"), ""))],
                snapshot.Damaged.Count == 1 ? "Move it to the trash" : snapshot.Damaged.Count == 2 ? "Move both to the trash" : $"Move all {snapshot.Damaged.Count:N0} to the trash",
                _ => TrashDamagedRequested?.Invoke(this, snapshot.Damaged))
            {
                Note = "re-download them if you still want them",
            });
        }

        var tray = With(FileProblems.TrayFileInMods);
        if (tray.Count > 0)
        {
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.TrayInMods, "Tray files in Mods", tray.Count,
                "Saved households, lots and rooms only show up in the gallery from the Tray folder; in Mods the game ignores them.",
                MoveExamples(snapshot.TrayFiles, tray, null), "Fix all · move to Tray", _ => { }, snapshot.TrayFiles, ConfirmFix));
        }

        var deep = With(FileProblems.PackageTooDeep);
        if (deep.Count > 0)
        {
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.PackagesTooDeep, "Packages too deep", deep.Count,
                $"Your Resource.cfg loads packages at most {snapshot.MaxPackageDepth} folders inside Mods; {Them(deep.Count, "this one is", "these are")} deeper and don't load.",
                MoveExamples(snapshot.PackagesUp, deep, null), "Fix all · move up", _ => { }, snapshot.PackagesUp, ConfirmFix));
        }

        if (snapshot.Conflicts.Count > 0)
        {
            var rows = snapshot.Conflicts.Take(ConflictRows).Select(g => new ConflictRowViewModel(this, g, byId)).ToList();
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.Conflicts, "Resource conflicts", snapshot.Conflicts.Count,
                "Two packages change the same thing, so the game uses only one of them. Often harmless (two sets of one creator sharing a tuning); sometimes why an item looks wrong.",
                [], "", _ => { })
            {
                Conflicts = rows,
                Note = snapshot.Conflicts.Count > ConflictRows ? $"and {snapshot.Conflicts.Count - ConflictRows:N0} more" : "",
            });
        }

        var archives = With(FileProblems.UnextractedArchive);
        if (archives.Count > 0)
        {
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.Archives, "Archives in Mods", archives.Count,
                "The game can't read .zip, .rar or .7z files; what's inside only loads once it's extracted.",
                [.. archives.Select(i => new ProblemExample(i.File.RelativePath, ""))], "Show in folder",
                _ => system.RevealInExplorer(archives[0].FullPath))
            {
                Note = "Extract-and-sort comes later, with the Import inbox",
            });
        }

        var unreadable = snapshot.Items.Where(i => (i.File.Problems & FileProblems.Unreadable) != 0).ToList();
        if (unreadable.Count > 0)
        {
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.Unreadable, "Couldn't be read", unreadable.Count,
                "Another program had them open during the scan. Nothing is wrong with them as far as we know.",
                [.. unreadable.Select(i => new ProblemExample(i.File.RelativePath, ""))], "Scan again",
                _ => RescanRequested?.Invoke(this, EventArgs.Empty)));
        }

        if (snapshot.DuplicateGroups > 0)
        {
            var size = Formatting.FileSize(snapshot.DuplicateBytes, CultureInfo.CurrentCulture);
            cards.Add(new ProblemCardViewModel(
                ProblemCardKind.Duplicates, "Duplicates", snapshot.DuplicateGroups,
                $"{snapshot.DuplicateFiles:N0} files are copies or other versions of each other · {size} could be freed.",
                [], "Open Duplicates →", _ => OpenDuplicatesRequested?.Invoke(this, EventArgs.Empty)));
        }

        Cards = cards;
        var files = scripts.Count + snapshot.Damaged.Count + tray.Count + deep.Count + archives.Count + unreadable.Count;
        var kinds = cards.Count(c => c.Kind != ProblemCardKind.Duplicates);
        var when = snapshot.LastScanUtc is { } scanned
            ? " · from the last scan, " + Formatting.When(scanned, time.GetUtcNow(), time.LocalTimeZone, CultureInfo.CurrentCulture)
            : "";
        SummaryText = kinds == 0 ? "" : $"{(kinds == 1 ? "1 kind" : $"{kinds} kinds")} · {(files == 1 ? "1 file" : $"{files:N0} files")}{when}";
    }

    [RelayCommand]
    private void Rescan() => RescanRequested?.Invoke(this, EventArgs.Empty);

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

    internal void RequestDismiss(ConflictGroup group) => DismissConflictRequested?.Invoke(this, group);

    internal void RequestDisable(IndexedFile file) => DisableRequested?.Invoke(this, file);

    private void ConfirmFix(ProblemCardViewModel card)
    {
        if (card.Fix is { IsExecutable: true } fix)
        {
            FixConfirmed?.Invoke(this, fix);
        }
    }

    /// <summary>The flagged files, each with the folder its fix moves it to ("→ SCRIPTS\"), in the plan's order.</summary>
    private static List<ProblemExample> MoveExamples(FixPlan plan, IReadOnlyList<LibraryItem> flagged, string? extension)
    {
        var targets = plan.Moves
            .Where(m => extension is null || m.From.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(m => m.From, m => m.To, StringComparer.OrdinalIgnoreCase);
        return
        [
            .. flagged
                .OrderBy(i => targets.ContainsKey(i.RootRelativePath) ? 0 : 1)
                .ThenBy(i => i.File.RelativePath, StringComparer.OrdinalIgnoreCase)
                .Select(i => new ProblemExample(i.File.RelativePath,
                    targets.TryGetValue(i.RootRelativePath, out var to) ? FolderOf(to) : "")),
        ];
    }

    /// <summary>"Mods\SCRIPTS\x.ts4script" → "SCRIPTS\"; "Tray\x.trayitem" → "Tray\".</summary>
    private static string FolderOf(string rootRelative)
    {
        var folder = Path.GetDirectoryName(rootRelative) ?? "";
        var inMods = folder.StartsWith("Mods\\", StringComparison.OrdinalIgnoreCase) ? folder[5..] : folder == "Mods" ? "" : folder;
        return inMods.Length == 0 ? "Mods\\" : inMods + "\\";
    }

    private static string Them(int count, string one, string many) =>
        count == 1 ? one : string.Format(CultureInfo.CurrentCulture, many, count);

    /// <summary>For tests: the items the page was last loaded with.</summary>
    internal IReadOnlyList<LibraryItem> Items => _items;
}
