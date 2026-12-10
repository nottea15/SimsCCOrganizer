using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Backups;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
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

    public OrganizePreviewViewModel(
        GamePaths paths, LibraryInfo library, IReadOnlyList<IndexedFile> files, CreatorRepository creators, BackupOptions backups, ILogger logger)
    {
        _paths = paths;
        _library = library;
        _files = files;
        _creators = creators;
        _backups = backups;
        _logger = logger;

        Templates =
        [
            new(FolderTemplate.CategoryCreator, "Browse by type first, then by who made it.", isRecommended: true, SelectTemplate),
            new(FolderTemplate.CreatorCategory, "One folder per creator: easy to update or remove a set.", isRecommended: false, SelectTemplate),
            new(FolderTemplate.CategorySubcategory, "Ignore creators; sort by body part or room.", isRecommended: false, SelectTemplate),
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

        if (Templates.Count > 3)
        {
            Templates.RemoveAt(3);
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
        nameof(ConflictCountText), nameof(HasConflicts), nameof(NoticeText), nameof(IsNothingToDo), nameof(ViolationText), nameof(HasViolations))]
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

    public bool IsNothingToDo => Plan is { IsExecutable: true, Moves.Count: 0 };

    public bool HasViolations => Plan is { IsExecutable: false };

    /// <summary>Never expected: the planner broke one of its own rules, so this plan must not run.</summary>
    public string ViolationText => Plan is { IsExecutable: false } plan
        ? $"This plan breaks a safety rule, so it can't be applied (please report it): {plan.Violations[0].Message}"
        : "";

    public bool CanApply => !IsPlanning && Error is null && Plan is { IsExecutable: true, Moves.Count: > 0 };

    public string ApplyText => Plan is { Moves.Count: > 0 } plan
        ? $"Apply organize · {(plan.Moves.Count == 1 ? "1 file" : $"{plan.Moves.Count:N0} files")}"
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
            var (items, size, free) = await Task.Run(() =>
            {
                var items = OrganizeItem.FromLibrary(_files, rules);
                var size = _files.Where(f => !f.Disabled).Sum(f => f.SizeBytes);
                return (items, size, ModsBackup.FreeSpace(_backups));
            });
            _items = items;
            Subtitle = $"{items.Count:N0} files · nothing changes until you press Apply";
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
        var options = new OrganizeOptions(Selected.Template, MaxPackageDepth, UnknownCreatorFolder, MoveTrayFiles);
        IsPlanning = true;
        try
        {
            var (plan, before, after) = await Task.Run(() =>
            {
                var plan = OrganizePlanner.Plan(_paths, items, options);
                return (plan, PlanTree.Before(items, plan), PlanTree.After(items, plan));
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

    private static string Count(int? value) => value is { } n ? n.ToString("N0", CultureInfo.CurrentCulture) : "–";

    [LoggerMessage(Level = LogLevel.Error, Message = "Planning the organize preview of {Root} failed")]
    private static partial void LogPreviewFailed(ILogger logger, string root, Exception exception);
}
