using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Organize wizard's Preview step (Figma frame 02): template cards and the rules checklist on the left; the
/// summary, the conflict notice and the before/after trees on the right; the backup choice in the footer. Every
/// change of template or rule plans again, off the UI thread; nothing on disk changes until Apply.
/// </summary>
public sealed partial class OrganizePreviewViewModel : ViewModelBase
{
    private readonly GamePaths _paths;
    private readonly LibraryInfo _library;
    private readonly IReadOnlyList<IndexedFile> _files;
    private readonly CreatorRepository _creators;
    private readonly BackupOptions _backups;
    private readonly ILogger _logger;
    private IReadOnlyList<OrganizeItem> _items = [];
    private int _planVersion;
    private Dictionary<string, long> _ids = [];
    private readonly Func<LockRequest, Task<LockSet>>? _requestLock;

    public OrganizePreviewViewModel(
        GamePaths paths, LibraryInfo library, IReadOnlyList<IndexedFile> files, CreatorRepository creators, BackupOptions backups, ILogger logger)
    {
        _paths = paths;
        _library = library;
        _files = files;
        _creators = creators;
        _backups = backups;
        _logger = logger;

        // A click on a folder in one tree opens or closes the folder with the same path in the other, if it has one.
        Before.FolderToggled = (path, open) => Follow(After, path, open);
        After.FolderToggled = (path, open) => Follow(Before, path, open);

        Templates =
        [
            new(FolderTemplate.CategoryCreator, "Browse by type first, then by who made it.", isRecommended: true, SelectTemplate),
            new(FolderTemplate.CreatorCategory, "One folder per creator: easy to update or remove a set.", isRecommended: false, SelectTemplate),
            new(FolderTemplate.CategorySubcategory, "Ignore creators; sort by body part or room.", isRecommended: false, SelectTemplate),
            new(FolderTemplate.FlatCategoryCreator, "Type and body part in one folder name (CAS_Hair), then the creator.", isRecommended: false, SelectTemplate),
        ];
        Selected = Templates[0];
        Selected.IsSelected = true;
        MaxPackageDepth = library.MaxPackageDepth >= 0 ? library.MaxPackageDepth : ResourceCfg.DefaultMaxPackageDepth;
    }

    public ObservableCollection<TemplateCardViewModel> Templates { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AfterPath))]
    public partial TemplateCardViewModel Selected { get; private set; }

    public int MaxPackageDepth { get; }

    /// <summary>The Resource.cfg rule in the checklist: always on, like the script rules.</summary>
    public string DepthRuleText => $"Packages ≤ {MaxPackageDepth} folders deep (Resource.cfg)";

    [ObservableProperty]
    public partial bool MoveTrayFiles { get; set; } = true;

    [ObservableProperty]
    public partial bool UnknownCreatorFolder { get; set; } = true;

    partial void OnMoveTrayFilesChanged(bool value) => Replan();

    partial void OnUnknownCreatorFolderChanged(bool value) => Replan();

    /// <summary>
    /// "Remove unneeded files and empty folders": readmes, pictures and links go to the app's trash, and folders left
    /// empty are removed. Off until the user ticks it; undoable like the rest.
    /// </summary>
    [ObservableProperty]
    public partial bool RemoveUnneeded { get; set; }

    partial void OnRemoveUnneededChanged(bool value)
    {
        OnPropertyChanged(nameof(HasTrash));
        Replan();
    }

    // ---- custom pattern ----

    [ObservableProperty]
    public partial bool IsEditingCustom { get; private set; }

    [ObservableProperty]
    public partial string CustomPattern { get; set; } = "";

    [ObservableProperty]
    public partial string? CustomError { get; private set; }

    partial void OnCustomPatternChanged(string value) => CustomError = null;

    [RelayCommand]
    private void StartCustom()
    {
        CustomPattern = Selected.Template.Pattern;
        IsEditingCustom = true;
    }

    [RelayCommand]
    private void CancelCustom() => IsEditingCustom = false;

    /// <summary>Checks the pattern and, if it is good, adds (or replaces) the "Custom" card and selects it.</summary>
    [RelayCommand]
    private void UseCustom()
    {
        if (!FolderTemplate.TryParse(CustomPattern, out var template, out var error))
        {
            CustomError = error;
            return;
        }

        IsEditingCustom = false;
        if (Templates.FirstOrDefault(t => t.Template.Equals(template)) is { } existing)
        {
            SelectTemplate(existing);
            return;
        }

        // One custom card at most, after the built-ins: a new pattern replaces the last one.
        if (Templates.Count > FolderTemplate.BuiltIn.Count)
        {
            Templates.RemoveAt(FolderTemplate.BuiltIn.Count);
        }

        var card = new TemplateCardViewModel(template, "Your own pattern.", isRecommended: false, SelectTemplate);
        Templates.Add(card);
        SelectTemplate(card);
    }

    private void SelectTemplate(TemplateCardViewModel card)
    {
        if (card == Selected)
        {
            return;
        }

        Selected.IsSelected = false;
        card.IsSelected = true;
        Selected = card;
        Replan();
    }

    // ---- the plan and what the right-hand side shows ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply), nameof(ApplyText), nameof(MoveCountText), nameof(NewFolderCountText),
        nameof(ConflictCountText), nameof(HasConflicts), nameof(NoticeText), nameof(IsNothingToDo), nameof(ViolationText), nameof(HasViolations),
        nameof(TrashCountText), nameof(TrashLabel), nameof(HasTrash))]
    public partial OrganizePlan? Plan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool IsPlanning { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    public partial string? Error { get; private set; }

    /// <summary>"1,674 files · nothing changes until you press Apply" (the wizard's subtitle on this step).</summary>
    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "Planning…";

    public PlanTreeViewModel Before { get; } = new();
    public PlanTreeViewModel After { get; } = new();

    public string BeforePath => _paths.Mods;
    public string AfterPath => $"Mods/{Selected.Template.Pattern}/";

    public string MoveCountText => Count(Plan?.Moves.Count);
    public string NewFolderCountText => Count(Plan?.Operation.Steps.Count(s => s.Action == StepAction.CreateDirectory));
    public string ConflictCountText => Count(Plan?.RenamedCount);
    public bool HasConflicts => Plan?.RenamedCount > 0;

    /// <summary>"Remove unneeded files": how many go to the trash, and how many empty folders go.</summary>
    public string TrashCountText => Count(Plan?.Trashed.Count);

    public string TrashLabel => Plan?.RemovedFolders.Count is { } folders
        ? $"to trash · {(folders == 1 ? "1 folder" : $"{folders:N0} folders")}"
        : "to trash";

    public bool HasTrash => RemoveUnneeded;

    public string NoticeText => Plan?.RenamedCount switch
    {
        1 => "1 name is already taken where its file goes: it will get “(2)” added.",
        > 1 and var n => $"{n:N0} names are already taken where their files go: they will get “(2)”, “(3)”… added.",
        _ => "",
    };

    /// <summary>"Review" shows only the conflicts in both trees; pressed again, everything.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewText))]
    public partial bool ShowConflictsOnly { get; set; }

    public string ReviewText => ShowConflictsOnly ? "Show all" : "Review";

    partial void OnShowConflictsOnlyChanged(bool value)
    {
        Before.ConflictsOnly = value;
        After.ConflictsOnly = value;
    }

    [RelayCommand]
    private void ToggleReview() => ShowConflictsOnly = !ShowConflictsOnly;

    /// <summary>"Keep Before and After in step": opening a folder on one side opens the same folder on the other.</summary>
    [ObservableProperty]
    public partial bool KeepTreesInStep { get; set; } = true;

    /// <summary>Opens every folder in both trees.</summary>
    [RelayCommand]
    private void ExpandAll()
    {
        Before.ExpandAll();
        After.ExpandAll();
    }

    /// <summary>Closes every folder in both trees but Mods (and Tray) themselves.</summary>
    [RelayCommand]
    private void CollapseAll()
    {
        Before.CollapseAll();
        After.CollapseAll();
    }

    private void Follow(PlanTreeViewModel other, string path, bool open)
    {
        if (KeepTreesInStep)
        {
            other.SetOpen(path, open);
        }
    }

    public bool IsNothingToDo => Plan is { IsExecutable: true, Operation.Steps.Count: 0 };

    public bool HasViolations => Plan is { IsExecutable: false };

    /// <summary>Never expected: the planner broke one of its own rules, so this plan must not run.</summary>
    public string ViolationText => Plan is { IsExecutable: false } plan
        ? $"This plan breaks a safety rule, so it can't be applied (please report it): {plan.Violations[0].Message}"
        : "";

    // A plan can be only trash steps or empty folders ("Remove unneeded files" on a tidy library): still worth applying.
    public bool CanApply => !IsPlanning && Error is null && Plan is { IsExecutable: true, Operation.Steps.Count: > 0 };

    public string ApplyText => Plan is { Operation.FileCount: > 0 and var files }
        ? $"Apply organize · {(files == 1 ? "1 file" : $"{files:N0} files")}"
        : "Apply organize";

    // ---- backup ----

    [ObservableProperty]
    public partial bool BackupFirst { get; set; } = true;

    /// <summary>False when the backup drive is too full: the box is unticked and disabled.</summary>
    [ObservableProperty]
    public partial bool CanBackup { get; private set; } = true;

    /// <summary>"(zip · ~18.7 GB, C:\ has 212 GB free)".</summary>
    [ObservableProperty]
    public partial string BackupText { get; private set; } = "";

    /// <summary>For tests: the plan being made, if any.</summary>
    internal Task Planning { get; private set; } = Task.CompletedTask;

    /// <summary>Detects creators with the rules saved so far (the review may have just added some) and plans.</summary>
    public async Task LoadAsync()
    {
        Error = null;
        IsPlanning = true;
        try
        {
            var rules = await _creators.GetRuleSetAsync();
            var (items, ids, size, free) = await Task.Run(() =>
            {
                var items = OrganizeItem.FromLibrary(_files, rules, Locks, Assignments);
                var ids = _files.Where(f => !f.Disabled).GroupBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
                var size = _files.Where(f => !f.Disabled).Sum(f => f.SizeBytes);
                return (items, ids, size, ModsBackup.FreeSpace(_backups));
            });
            _items = items;
            _ids = ids;
            ShowLocked();
            ShowBackupSpace(size, free);
        }
        catch (Exception e)
        {
            LogPreviewFailed(_logger, _paths.Root, e);
            Error = $"The library couldn't be read for organizing: {e.Message}";
            IsPlanning = false;
            return;
        }

        Replan();
        await Planning;
    }

    private void ShowBackupSpace(long size, long? free)
    {
        var culture = CultureInfo.CurrentCulture;
        var drive = Path.GetPathRoot(Path.GetFullPath(_backups.BackupsRoot)) ?? _backups.BackupsRoot;
        CanBackup = free is not { } f || f >= size + ModsBackup.SpareBytes;
        BackupFirst = BackupFirst && CanBackup;
        BackupText = free is { } freeBytes
            ? CanBackup
                ? $"(zip · ~{Formatting.FileSize(size, culture)}, {drive} has {Formatting.FileSize(freeBytes, culture)} free)"
                : $"(not enough space: needs ~{Formatting.FileSize(size, culture)}, {drive} has {Formatting.FileSize(freeBytes, culture)} free)"
            : $"(zip · ~{Formatting.FileSize(size, culture)})";
    }

    private void Replan() => Planning = ReplanAsync();

    private async Task ReplanAsync()
    {
        // Each change starts a new plan; an older one that finishes later is dropped.
        var version = ++_planVersion;
        var items = _items;
        var locks = Locks;
        var categories = Categories;
        var options = new OrganizeOptions(Selected.Template, MaxPackageDepth, UnknownCreatorFolder, MoveTrayFiles)
        {
            Locks = locks,
            Categories = categories,
            RemoveUnneeded = RemoveUnneeded,
        };
        IsPlanning = true;
        try
        {
            var (plan, before, after) = await Task.Run(() =>
            {
                var plan = OrganizePlanner.Plan(_paths, items, options);
                return (plan, PlanTree.Before(items, plan, locks, categories), PlanTree.After(items, plan, locks, categories));
            });
            if (version != _planVersion)
            {
                return;
            }

            Error = null;
            ShowConflictsOnly = false;
            Before.Load([before]);
            After.Load(after);
            Plan = plan;
        }
        catch (Exception e)
        {
            if (version != _planVersion)
            {
                return; // an older plan's problem: a newer plan replaces it anyway
            }

            LogPreviewFailed(_logger, _paths.Root, e);
            Error = $"The new layout couldn't be worked out: {e.Message}";
        }
        finally
        {
            if (version == _planVersion)
            {
                IsPlanning = false;
            }
        }
    }

    // ---- category names ----

    /// <summary>The library's category names (Feature C): what the plan calls the category folders.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CategoriesSummary))]
    public partial CategoryCatalog Categories { get; set; } = CategoryCatalog.Default;

    /// <summary>"2 renamed · 1 own folder", or "Built-in names and folders".</summary>
    public string CategoriesSummary
    {
        get
        {
            var renamed = Categories.Names.Count(e => e.Name is not null || e.ShortName is not null);
            var folders = Categories.Names.Count(e => e.Folder is not null);
            List<string> parts = [];
            if (renamed > 0)
            {
                parts.Add($"{renamed} renamed");
            }

            if (folders > 0)
            {
                parts.Add(folders == 1 ? "1 own folder" : $"{folders} own folders");
            }

            return parts.Count == 0 ? "Built-in names and folders" : string.Join(" · ", parts);
        }
    }

    /// <summary>Opens the Categories screen over the wizard; returns the saved names, or null when cancelled.</summary>
    internal Func<CategoryCatalog, Task<CategoryCatalog?>>? EditCategories { get; set; }

    /// <summary>"Category names…": rename, save, and the plan is worked out again with the new folder names.</summary>
    [RelayCommand]
    private async Task EditCategoriesAsync()
    {
        if (EditCategories is null || await EditCategories(Categories) is not { } saved)
        {
            return;
        }

        Categories = saved;
        Replan();
        await Planning;
    }

    // ---- locks ----

    /// <summary>What the user locked when the wizard opened; replaced when a row of the Before tree is locked.</summary>
    public LockSet Locks { get; set; } = LockSet.Empty;

    /// <summary>The files the user put in another category (Feature D): organize sorts them by it.</summary>
    public IReadOnlyDictionary<long, CategoryKey> Assignments { get; set; } = new Dictionary<long, CategoryKey>();

    /// <summary>Saves a lock (the shell's, with its Undo notice) and returns the locks as they are now. Null: no Lock buttons.</summary>
    public Func<LockRequest, Task<LockSet>>? RequestLock
    {
        get => _requestLock;
        init
        {
            _requestLock = value;
            Before.LockRequested = value is null ? null : node => Planning = LockAsync(node);
        }
    }

    /// <summary>The summary tile: "236" and "locked · 3 folders, 5 files". Hidden when nothing is locked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocked))]
    public partial int LockedCount { get; private set; }

    public bool HasLocked => LockedCount > 0;

    [ObservableProperty]
    public partial string LockedDetail { get; private set; } = "";

    private void ShowLocked()
    {
        LockedCount = _items.Count(i => i.Locked);
        var folders = Locks.Folders.Count;
        var files = _items.Count(i => i.Locked && Locks.FolderHolding(i.RelativePath) is null && _ids.TryGetValue(i.RelativePath, out var id) && Locks.FileIds.Contains(id));
        var parts = new List<string>();
        if (folders > 0)
        {
            parts.Add(folders == 1 ? "1 folder" : $"{folders:N0} folders");
        }

        if (files > 0)
        {
            parts.Add(files == 1 ? "1 file" : $"{files:N0} files");
        }

        LockedDetail = parts.Count == 0 ? "locked" : "locked · " + string.Join(", ", parts);
        Subtitle = LockedCount > 0
            ? $"{_items.Count:N0} files · {LockedCount:N0} locked · nothing changes until you press Apply"
            : $"{_items.Count:N0} files · nothing changes until you press Apply";
    }

    /// <summary>"Lock" or "Unlock" on a Before row: saved for good (not just this run), then the plan is worked out again.</summary>
    private async Task LockAsync(PlanTreeNode node)
    {
        if (_requestLock is null || node.ModsPath is not { } path)
        {
            return;
        }

        LockRequest? request = node.IsFolder
            ? LockRequest.ForFolder(node.CanUnlock ? LockAction.UnlockFolder : LockAction.LockFolder, path)
            : _ids.TryGetValue(path, out var id) ? new LockRequest(node.CanUnlock ? LockAction.UnlockFiles : LockAction.LockFiles, [id]) : null;
        if (request is null)
        {
            return;
        }

        // Counts as planning from the click on: until the new plan is ready, Apply would run the old one, which
        // still moves what is being locked (or keeps what is being unlocked).
        var version = ++_planVersion;
        IsPlanning = true;
        try
        {
            Locks = await _requestLock(request);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogPreviewFailed(_logger, _paths.Root, e);
            Error = $"The lock couldn't be saved: {e.Message}";
            if (version == _planVersion)
            {
                IsPlanning = false;
            }

            return;
        }

        _items = [.. _items.Select(i => i with { Locked = Locks.IsLocked(_ids.GetValueOrDefault(i.RelativePath, -1), i.RelativePath) })];
        ShowLocked();
        Replan();
        await Planning;
    }

    private static string Count(int? value) => value is { } n ? n.ToString("N0", CultureInfo.CurrentCulture) : "–";

    [LoggerMessage(Level = LogLevel.Error, Message = "Planning the organize preview of {Root} failed")]
    private static partial void LogPreviewFailed(ILogger logger, string root, Exception exception);
}
