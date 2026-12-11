using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Merging;
using SimsModManager.Core.Packages;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// "Merge into one package" over the library (design/phase8.html 08c): the name and folder of the merged file, the
/// pre-check as a checklist (what goes in, what stays out and why, shared resources and what to do with them,
/// the archive), then the merge's progress. The checking and the merge itself are the shell's (delegates), so this
/// stays a plain view model.
/// </summary>
public sealed partial class MergeDialogViewModel : ViewModelBase, IDisposable
{
    private readonly Func<CollisionPolicy, CancellationToken, Task<MergeCheck>> _check;
    private readonly Func<MergeRequest, IProgress<MergeProgress>, Task> _run;
    private readonly string _folder;
    private CancellationTokenSource? _checking;

    public MergeDialogViewModel(
        IReadOnlyList<LibraryItem> items,
        Func<CollisionPolicy, CancellationToken, Task<MergeCheck>> check,
        Func<MergeRequest, IProgress<MergeProgress>, Task> run,
        string freeSpaceText)
    {
        _check = check;
        _run = run;
        FreeSpaceText = freeSpaceText;
        _folder = CommonFolder(items);
        Name = SuggestName(items);
        Subtitle = $"{DescribeSelection(items)} · {items.Count:N0} files picked in the library";
    }

    public event EventHandler? Closed;

    public string Title { get; } = "Merge into one package";
    public string Subtitle { get; }
    public string FreeSpaceText { get; }

    /// <summary>The merged file's name, without ".package".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem), nameof(HasNameProblem), nameof(TargetPath))]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand))]
    public partial string Name { get; set; }

    public string FolderText => $"Mods\\{(_folder.Length == 0 ? "" : _folder + "\\")}";
    public string FolderHint => $"Saved in {FolderText}, where these files are now.";

    public string NameProblem =>
        Name.Trim().Length == 0 ? "Give it a name."
        : Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "A file name can't contain \\ / : * ? \" < > |"
        : "";

    public bool HasNameProblem => NameProblem.Length > 0;

    public string TargetPath => Path.Combine("Mods", _folder, Name.Trim() + ".package");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLeaveOut), nameof(IsNewerWins))]
    public partial CollisionPolicy Policy { get; private set; }

    public bool IsLeaveOut => Policy == CollisionPolicy.LeaveOut;
    public bool IsNewerWins => Policy == CollisionPolicy.NewerWins;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lines), nameof(HasCollisions), nameof(CollisionLine), nameof(FooterText), nameof(MergeText), nameof(NewerText))]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand))]
    public partial MergeCheck? Check { get; private set; }

    /// <summary>Why the check couldn't run (the folder vanished? out of memory?); Merge stays off.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lines), nameof(FooterText))]
    public partial string? CheckError { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand))]
    public partial bool IsChecking { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup))]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand), nameof(CloseCommand))]
    public partial bool IsRunning { get; private set; }

    public bool IsSetup => !IsRunning;

    [ObservableProperty]
    public partial IReadOnlyList<MergeStageRow> Stages { get; private set; } = [];

    [ObservableProperty]
    public partial double ProgressPercent { get; private set; }

    public string RunningTitle => $"Merging {Name.Trim()}…";

    /// <summary>The checklist, without the shared-resources row (it has radio buttons; see <see cref="CollisionLine"/>).</summary>
    public IReadOnlyList<MergeCheckLine> Lines =>
        CheckError is { } error ? [new MergeCheckLine(MergeCheckIcon.Warn, "Couldn't check these files", ": " + error)]
        : Check is { } check ? BuildLines(check) : [];

    public bool HasCollisions => Check?.Collisions.Count > 0;

    public MergeCheckLine? CollisionLine => Check is { Collisions.Count: > 0 } check ? BuildCollisionLine(check) : null;

    public string NewerText => Check?.Collisions is [var first, ..]
        ? $"Merge, using the copy from the newer file ({first.Winner.LastWriteUtc.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture)})"
        : "Merge, using the copy from the newer file";

    public string FooterText =>
        Check is { } check ? $"{check.Included.Count:N0} files → 1 package · the game must be closed"
        : CheckError is not null ? "Nothing to merge" : "Checking…";

    public string MergeText => Check is { } check ? $"Merge {check.Included.Count:N0} files" : "Merge";

    /// <summary>Runs the first check. The shell awaits it right after opening the dialog.</summary>
    public Task LoadAsync() => RecheckAsync();

    [RelayCommand]
    private Task SetPolicy(CollisionPolicy policy)
    {
        if (policy == Policy || IsRunning)
        {
            return Task.CompletedTask;
        }

        Policy = policy;
        return RecheckAsync();
    }

    private async Task RecheckAsync()
    {
        // The earlier check may still be running with its token: cancel it, and let it finish with it undisposed
        // (a CancellationTokenSource without a timer holds nothing that needs releasing).
        _checking?.Cancel();
        var cancel = _checking = new CancellationTokenSource();
        IsChecking = true;
        try
        {
            var check = await _check(Policy, cancel.Token);
            if (!cancel.IsCancellationRequested)
            {
                CheckError = null;
                Check = check;
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // A newer check replaced this one.
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Shown in the dialog, not thrown: a command's exception would reach the UI thread's handler and close the app.
            // A check that was replaced or closed meanwhile has nothing to show.
            if (!cancel.IsCancellationRequested)
            {
                Check = null;
                CheckError = e.Message;
            }
        }
        finally
        {
            if (_checking == cancel)
            {
                IsChecking = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanMerge))]
    private async Task MergeAsync()
    {
        if (Check is not { } check)
        {
            return;
        }

        IsRunning = true;
        OnPropertyChanged(nameof(RunningTitle));
        ShowProgress(new MergeProgress(MergeStage.Checking, check.Included.Count, check.Included.Count));
        try
        {
            await _run(new MergeRequest(check, TargetPath), new Progress<MergeProgress>(ShowProgress));
        }
        finally
        {
            // The shell closes the dialog after a run, whatever the outcome (the banner tells a refusal), without
            // going through Close: let go of the check's token here.
            IsRunning = false;
            Dispose();
        }
    }

    private bool CanMerge() => !IsRunning && !IsChecking && !HasNameProblem && Check is { CanMerge: true };

    [RelayCommand(CanExecute = nameof(IsSetup))]
    private void Close()
    {
        _checking?.Cancel();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _checking?.Cancel();
        _checking?.Dispose();
        _checking = null;
    }

    private void ShowProgress(MergeProgress progress)
    {
        var count = Check?.Included.Count ?? 0;
        var stage = progress.Stage;
        MergeStageRow Row(MergeStage at, string done, string now) =>
            new(stage > at ? done : now, IsDone: stage > at, IsNow: stage == at);

        var counter = progress.Total > 0 ? $" · {progress.Done:N0} / {progress.Total:N0}" : "";
        Stages =
        [
            Row(MergeStage.Checking, $"Checked {count:N0} files", $"Checking {count:N0} files"),
            Row(MergeStage.ZippingOriginals, "Zipped the originals", "Zipping the originals" + (stage == MergeStage.ZippingOriginals ? counter : "")),
            Row(MergeStage.WritingPackage, "Wrote the merged package", "Writing the merged package" + (stage == MergeStage.WritingPackage ? counter : "")),
            Row(MergeStage.MovingFiles, "Took the originals out of Mods", "Taking the originals out of Mods" + (stage == MergeStage.MovingFiles ? counter : "")),
        ];

        // Four equal parts, the current one filled by its own counter.
        var within = progress.Total > 0 ? (double)progress.Done / progress.Total : 0;
        ProgressPercent = Math.Min(100, ((int)stage + (stage == MergeStage.Done ? 0 : within)) * 25);
    }

    private List<MergeCheckLine> BuildLines(MergeCheck check)
    {
        var size = Formatting.FileSize(check.TotalBytes, CultureInfo.CurrentCulture);
        var limit = Formatting.FileSize(MergeLimits.MaxBytes, CultureInfo.CurrentCulture);
        var lines = new List<MergeCheckLine>
        {
            check.IsTooBig
                ? new(MergeCheckIcon.Warn, $"{Packages(check.Included.Count)} · {size}", " is over the limit: pick fewer files", $"limit {limit}")
                : check.Included.Count < 2
                    ? new(MergeCheckIcon.Warn, "Fewer than two packages", " can go in, so there's nothing to merge", $"limit {limit}")
                    : new(MergeCheckIcon.Ok, $"{Packages(check.Included.Count)} · {size}", " go in: CAS and Build/Buy only", $"limit {limit}"),
        };

        foreach (var group in check.Excluded.Where(e => e.Reason != MergeExclusionReason.SharesResources).GroupBy(e => e.Reason).OrderBy(g => g.Key))
        {
            var files = group.Select(e => e.File).ToList();
            lines.Add(new MergeCheckLine(MergeCheckIcon.Out, $"{files.Count:N0} left out:", " " + ReasonText(group.Key), "stays separate", Names(files.Select(f => f.RelativePath))));
        }

        lines.Add(new MergeCheckLine(MergeCheckIcon.Ok, "Originals are kept", " in a zip in the app's merge archive, so Unmerge gives back the exact files", FreeSpaceText));
        if (!check.Excluded.Any(e => e.Reason == MergeExclusionReason.Script))
        {
            lines.Add(new MergeCheckLine(MergeCheckIcon.Ok, "", "No script mods: they can never be merged"));
        }

        return lines;
    }

    private static MergeCheckLine BuildCollisionLine(MergeCheck check)
    {
        var files = check.Collisions.SelectMany(c => c.Files).DistinctBy(f => f.Id).ToList();
        var first = check.Collisions[0].Key;
        var right = check.Collisions.Count == 1
            ? $"{Labels.ResourceTypeName(first.Type)} {ShortInstance(first)}"
            : $"{check.Collisions.Count:N0} resources";
        return new MergeCheckLine(MergeCheckIcon.Warn, $"{files.Count:N0} files share a resource", ": a merged package can hold only one copy", right, Names(files.Select(f => f.RelativePath), " and "));
    }

    private static string ShortInstance(Tgi key)
    {
        var hex = key.Instance.ToString("X16", CultureInfo.InvariantCulture);
        return $"0x{hex[..4]}…{hex[^4..]}";
    }

    private static string ReasonText(MergeExclusionReason reason) => reason switch
    {
        MergeExclusionReason.Script => "script mods can never be merged",
        MergeExclusionReason.Tuning => "gameplay tuning, it changes with game patches",
        MergeExclusionReason.Disabled => "disabled, so the merged file would turn them on",
        MergeExclusionReason.Damaged => "damaged or unreadable",
        MergeExclusionReason.CantRead => "missing or can't be opened now (scan again?)",
        _ => "not Create-a-Sim or Build/Buy",
    };

    private static string Packages(int count) => count == 1 ? "1 package" : $"{count:N0} packages";

    private static string Names(IEnumerable<string> paths, string separator = ", ")
    {
        var names = paths.Select(Path.GetFileName).ToList();
        return names.Count <= 3 ? string.Join(separator, names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3:N0} more";
    }

    /// <summary>The deepest folder (inside Mods) all the picked files are in: where the merged file goes.</summary>
    private static string CommonFolder(IReadOnlyList<LibraryItem> items)
    {
        var folders = items.Where(i => !i.IsDisabled).Select(i => i.Folder.Split('\\', StringSplitOptions.RemoveEmptyEntries)).ToList();
        if (folders.Count == 0)
        {
            return "";
        }

        var common = folders[0].AsEnumerable();
        foreach (var folder in folders.Skip(1))
        {
            common = common.Zip(folder).TakeWhile(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)).Select(p => p.First).ToList();
        }

        return string.Join('\\', common);
    }

    /// <summary>"simsTrouble_Hair_merged": the creator most of them share, and what they are.</summary>
    private static string SuggestName(IReadOnlyList<LibraryItem> items)
    {
        var parts = new List<string>();
        if (MainCreator(items) is { } creator)
        {
            parts.Add(creator);
        }

        parts.Add(Kind(items));
        parts.Add("merged");
        var name = string.Join('_', parts);
        return new string([.. name.Where(c => !Path.GetInvalidFileNameChars().Contains(c) && !char.IsWhiteSpace(c))]);
    }

    private static string DescribeSelection(IReadOnlyList<LibraryItem> items) =>
        MainCreator(items) is { } creator ? $"{creator} · {Kind(items)}" : Kind(items);

    private static string? MainCreator(IReadOnlyList<LibraryItem> items)
    {
        var top = items.GroupBy(i => i.Creator?.Name).OrderByDescending(g => g.Count()).FirstOrDefault();
        return top?.Key is { } name && top.Count() * 2 > items.Count ? name : null;
    }

    private static string Kind(IReadOnlyList<LibraryItem> items)
    {
        var classes = items.Select(i => i.File.Classification).ToList();
        if (classes.Count == 0)
        {
            return "CC";
        }

        if (classes.All(c => c.Category == Category.CreateASim) && classes.Select(c => c.CasSubcategory).Distinct().Count() == 1 && classes[0].CasSubcategory is { } sub)
        {
            return items[0].CategoryNames.Subcategory(sub);
        }

        return classes.All(c => c.Category == Category.BuildBuy) ? "BuildBuy" : classes.All(c => c.Category == Category.CreateASim) ? "CAS" : "CC";
    }
}
