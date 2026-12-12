using System.Globalization;
using Avalonia.Media;
using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One row of the virtualized library list. Avalonia has no virtualizing wrap panel with group headers, so the
/// grouped grid is flattened into rows: a header per group, then rows of up to N cards. Only the rows on screen
/// get controls, which keeps 20k items smooth.
/// </summary>
public abstract class LibraryRow
{
    /// <summary>Called by the view when the row's controls are created or recycled. Cards load thumbnails then.</summary>
    public virtual void Realize()
    {
    }

    public virtual void Unrealize()
    {
    }
}

public sealed class GroupHeaderRow(LibraryGroup group, LibraryViewModel owner, bool isFirst) : LibraryRow
{
    private readonly FolderLock _lock = FolderLock.Of(group, owner);

    /// <summary>The group's items. Replaced when the row is reused for an equal-looking group after a reload.</summary>
    public LibraryGroup Group { get; internal set; } = group;
    public LibraryViewModel Owner { get; } = owner;
    public string Title => Group.Title;

    /// <summary>A folder group's folder under Mods ("My Hair Collection"); "" for other groups and for Mods itself.</summary>
    public string Folder => _lock.Folder;

    /// <summary>The locked folder this one is, or is in; null when it isn't locked.</summary>
    public string? LockedBy => _lock.LockedBy;

    public bool IsFolderLocked => _lock.LockedBy is not null;

    /// <summary>"Lock folder" shows on every folder header except Mods itself and folders already locked.</summary>
    public bool CanLockFolder => _lock.Folder.Length > 0 && _lock.LockedBy is null;

    /// <summary>The sentence next to the count: what the lock means, or (in the Locked list) that the folder isn't locked.</summary>
    public string? LockHint => _lock.Hint;

    // ---- a category's own folder (Feature F) ----

    /// <summary>The category whose own folder this is (exactly this folder), or null.</summary>
    public CategoryKey? CategoryFolderOf { get; } = CategoryFolder(group, owner);

    public bool IsCategoryFolder => CategoryFolderOf is not null;

    /// <summary>"Hair folder", on the header of the folder the user chose for Hair.</summary>
    public string CategoryFolderText => CategoryFolderOf is { } key ? $"{Owner.Names.Of(key)} folder" : "";

    /// <summary>"Use as category folder…" on any other folder in Mods (not Mods itself, nor Mods_Disabled).</summary>
    public bool CanUseAsCategoryFolder => _lock.Folder.Length > 0 && CategoryFolderOf is null && !Group.Items.All(i => i.File.Disabled);
    public bool IsLockHintMuted => _lock.LockedBy is null;

    public string UnlockFolderTip => string.Equals(_lock.LockedBy, _lock.Folder, StringComparison.OrdinalIgnoreCase)
        ? $"Unlock: Organize may move {(Group.Items.Count == 1 ? "this file" : $"these {Group.Items.Count:N0} files")} again."
        : $"Unlocks “{_lock.LockedBy}”, which this folder is in: Organize may move its files again.";

    /// <summary>The first header sits flush with the top; later ones get space above to separate the groups.</summary>
    public bool IsFirst { get; } = isFirst;

    public string CountText => Group.Items.Count == 1 ? "1 item" : $"{Group.Items.Count.ToString("N0", CultureInfo.CurrentCulture)} items";

    public bool IsCreatorGroup => Group.Kind == GroupBy.Creator;

    /// <summary>A folder group: its header starts with a folder icon (design/categories.html frame 3).</summary>
    public bool IsFolderGroup => Group.Kind == GroupBy.Folder;
    public bool IsUnknownCreator => IsCreatorGroup && Group.Key.Length == 0;
    public string Initials => IsUnknownCreator ? "?" : Labels.Initials(Group.Title);
    public Color AvatarColor => IsUnknownCreator ? Labels.UnknownCreatorColor : Labels.AvatarColor(Group.Key);

    /// <summary>How sure the detector is about this creator: the average over the group's files ("● 92% confident").</summary>
    public int? ConfidencePercent { get; } = ConfidenceOf(group);

    public string? ConfidenceText => ConfidencePercent is { } p ? $"● {p}% confident" : null;
    public bool IsMidConfidence => ConfidencePercent < Labels.HighConfidencePercent;

    /// <summary>True when a header for <paramref name="group"/> would look exactly like this one, so it can be reused.</summary>
    internal bool ShowsSameAs(LibraryGroup group, bool isFirst) =>
        IsFirst == isFirst && Group.Kind == group.Kind && Group.Key == group.Key && Group.Title == group.Title
        && Group.Items.Count == group.Items.Count && ConfidencePercent == ConfidenceOf(group)
        && _lock == FolderLock.Of(group, Owner) && CategoryFolderOf == CategoryFolder(group, Owner);

    private static CategoryKey? CategoryFolder(LibraryGroup group, LibraryViewModel owner)
    {
        if (group.Kind != GroupBy.Folder || group.Items.Count == 0 || group.Items[0].Folder.Length == 0)
        {
            return null;
        }

        var folder = group.Items[0].Folder;
        var catalog = owner.Names.Catalog;
        return catalog.Keys.Where(k => string.Equals(catalog.OwnFolderOf(k), folder, StringComparison.OrdinalIgnoreCase))
            .Select(k => (CategoryKey?)k).FirstOrDefault();
    }

    /// <summary>What a folder header shows about locking, worked out once per header.</summary>
    private readonly record struct FolderLock(string Folder, string? LockedBy, string? Hint)
    {
        public static FolderLock Of(LibraryGroup group, LibraryViewModel owner)
        {
            if (group.Kind != GroupBy.Folder || group.Items.Count == 0 || group.Items[0].Folder.Length == 0)
            {
                return new FolderLock("", null, null);
            }

            var folder = group.Items[0].Folder;
            var lockedBy = owner.Locks.FolderLocking(folder);
            var hint = lockedBy is null
                ? owner.Scope.Kind == ScopeKind.Locked ? "The folder itself isn't locked" : null
                : string.Equals(lockedBy, folder, StringComparison.OrdinalIgnoreCase)
                    ? "Locked: Organize won't move these files"
                    : $"Locked with “{lockedBy}”: Organize won't move these files";
            return new FolderLock(folder, lockedBy, hint);
        }
    }

    private static int? ConfidenceOf(LibraryGroup group) => group.Kind == GroupBy.Creator && group.Key.Length > 0 && group.Items.Count > 0
        ? (int)Math.Round(group.Items.Average(i => i.Creator?.Confidence ?? 0) * 100, MidpointRounding.AwayFromZero)
        : null;
}

public sealed class CardRow(IReadOnlyList<CardViewModel> cards, int columns) : LibraryRow
{
    public IReadOnlyList<CardViewModel> Cards { get; } = cards;

    /// <summary>Cards per row. The last row of a group may hold fewer cards but keeps the same column width.</summary>
    public int Columns { get; } = columns;

    public override void Realize()
    {
        foreach (var card in Cards)
        {
            card.Realize();
        }
    }

    public override void Unrealize()
    {
        foreach (var card in Cards)
        {
            card.Unrealize();
        }
    }
}
