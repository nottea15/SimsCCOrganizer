using System.Text;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One file as the library shows it: the indexed data plus what's derived for display (a readable name, the
/// detected creator, the folder). Built once per load, off the UI thread, and immutable except for the lock state:
/// locking changes no files, so <see cref="ApplyLocks"/> updates it in place instead of reloading the library.
/// </summary>
public sealed class LibraryItem
{
    /// <summary>
    /// Items for a whole library. Creator detection needs every file at once (shared names, same-zip groups),
    /// so this is the way the shell builds them.
    /// </summary>
    public static IReadOnlyList<LibraryItem> BuildAll(
        IReadOnlyList<IndexedFile> files, GamePaths paths, IReadOnlySet<long> duplicateIds, CreatorRuleSet rules,
        IReadOnlyDictionary<long, int>? mergedFrom = null, LockSet? locks = null, CategoryLabels? names = null,
        IReadOnlyDictionary<long, CategoryKey>? assignments = null)
    {
        names ??= CategoryLabels.Default;
        var creators = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(f.RelativePath, f.Zone))], rules);
        var items = files.Select((f, i) => new LibraryItem(f, paths, duplicateIds.Contains(f.Id), creators[i])
        {
            MergedFrom = mergedFrom?.GetValueOrDefault(f.Id) ?? 0,
            CategoryNames = names,
            // A category deleted since (or from a newer version) shows the file as detected.
            AssignedKey = assignments is not null && assignments.TryGetValue(f.Id, out var key) && names.Catalog.Knows(key) ? key : null,
        }).ToList();
        foreach (var item in items)
        {
            item.ApplyLocks(locks ?? LockSet.Empty);
        }

        return items;
    }

    public LibraryItem(IndexedFile file, GamePaths paths, bool isDuplicate, CreatorMatch? detected)
    {
        File = file;
        FullPath = Path.Combine(paths.FolderFor(file.Disabled), file.RelativePath);
        RootRelativePath = GamePaths.RootRelative(file.RelativePath, file.Disabled);
        IsDuplicate = isDuplicate;
        Detected = detected;

        var separator = file.RelativePath.LastIndexOfAny(['\\', '/']);
        FileName = file.RelativePath[(separator + 1)..];
        Folder = separator < 0 ? "" : file.RelativePath[..separator];
        DisplayName = ReadableName(FileName, detected);
        Source = DownloadSource.From(file.Zone) is { } source ? source.Site ?? (source.ArchivePath is not null ? ZipSource : null) : null;

        // Everything search looks at, upper-cased once so each keystroke is a plain ordinal Contains.
        SearchKey = string.Join('\n', DisplayName, file.RelativePath, Creator?.Name ?? "").ToUpperInvariant();
    }

    public IndexedFile File { get; }

    /// <summary>For a package this app merged: how many files went into it (0 otherwise).</summary>
    public int MergedFrom { get; init; }

    public bool IsMerged => MergedFrom > 0;
    public string FullPath { get; }

    /// <summary>"Mods\CAS\a.package" or "Mods_Disabled\CAS\a.package": what the details pane shows.</summary>
    public string RootRelativePath { get; }
    public string FileName { get; }

    /// <summary>The folder below Mods or Mods_Disabled ("CAS\Hair"), or "" for files directly in it.</summary>
    public string Folder { get; }

    /// <summary>"simsTrouble_WavyBob_Hair.package" → "Wavy Bob Hair". The in-game name, when the package has one,
    /// is read on demand by the details panel.</summary>
    public string DisplayName { get; }

    /// <summary>The detector's best guess, however sure. Below the threshold it is only a suggestion.</summary>
    public CreatorMatch? Detected { get; }

    /// <summary>The Source filter's label for a file Windows only knows came out of a zip on this computer.</summary>
    public const string ZipSource = "A zip file";

    /// <summary>Where it was downloaded from ("Patreon", "The Sims Resource"), <see cref="ZipSource"/>, or null: unknown.</summary>
    public string? Source { get; }

    /// <summary>The creator the library sorts and groups by: the detected one when it is sure enough.</summary>
    public CreatorMatch? Creator => Detected is { IsConfident: true } ? Detected : null;
    public bool IsDuplicate { get; }
    /// <summary>The colour family of the category the file is shown in (worked out once: the category can't change in place).</summary>
    public CategoryStyle Style => field ??= CategoryStyle.For(Key, CategoryNames.Catalog, File.Problems);

    /// <summary>The library's category names (the user's renames included), for the tag and the category texts.</summary>
    public CategoryLabels CategoryNames { get; init; } = CategoryLabels.Default;

    /// <summary>
    /// What the classifier detected, as a category key: Create-a-Sim files by subcategory (Other when it couldn't
    /// tell), as the sidebar lists them.
    /// </summary>
    public CategoryKey DetectedKey => File.Classification.Category == Category.CreateASim
        ? new(Category.CreateASim, File.Classification.CasSubcategory ?? CasSubcategory.Other)
        : new(File.Classification.Category);

    /// <summary>The category the user put this file in ("Move to category…"), or null.</summary>
    public CategoryKey? AssignedKey { get; init; }

    public bool IsAssigned => AssignedKey is not null;

    /// <summary>The category the library shows, groups and filters the file by: the user's choice, else what was detected.</summary>
    public CategoryKey Key => AssignedKey ?? DetectedKey;

    /// <summary>The category itself, or the subcategory's category.</summary>
    public CategoryKey TopKey => CategoryNames.Catalog.TopOf(Key);

    /// <summary>The card's tag: "Hair", "Build/Buy", the user's name for it, or the category they chose.</summary>
    public string Tag => AssignedKey is { } key ? CategoryNames.Of(key) : CategoryNames.Tag(File.Classification);

    public string CategoryLabel => CategoryNames.Of(TopKey);

    /// <summary>The subcategory's name (Hair, or one of the user's), or null.</summary>
    public string? SubcategoryLabel =>
        CategoryNames.Catalog.IsSubcategory(Key) && (IsAssigned || File.Classification.CasSubcategory is not null) ? CategoryNames.Of(Key) : null;

    /// <summary>"Create-a-Sim › Hair": what the classifier detected, for the details pane's "Detected:".</summary>
    public string DetectedLabel => CategoryNames.Path(DetectedKey);
    public string SearchKey { get; }

    public long Id => File.Id;
    public bool IsDisabled => File.Disabled;
    public bool HasProblem => File.Problems != Core.Scanning.FileProblems.None;

    /// <summary>The user locked this file on its own (organize leaves it where it is).</summary>
    public bool IsLockedOnItsOwn { get; private set; }

    /// <summary>The locked folder this file is in (under Mods or Mods_Disabled), or null.</summary>
    public string? LockedWithFolder { get; private set; }

    public bool IsLocked => IsLockedOnItsOwn || LockedWithFolder is not null;

    /// <summary>Why it's locked, for the card's lock icon: the folder wins, because that's what to unlock.</summary>
    public string LockTip => LockedWithFolder is { } folder
        ? $"Locked with its folder “{folder}”. Organize won't move it."
        : "Locked. Organize won't move this file.";

    /// <summary>Takes the lock state from <paramref name="locks"/>. Returns whether it changed.</summary>
    internal bool ApplyLocks(LockSet locks)
    {
        var own = locks.FileIds.Contains(Id);
        var folder = locks.FolderHolding(File.RelativePath);
        if (own == IsLockedOnItsOwn && folder == LockedWithFolder)
        {
            return false;
        }

        IsLockedOnItsOwn = own;
        LockedWithFolder = folder;
        return true;
    }

    /// <summary>
    /// A package that the scan could read: worth opening for its name and thumbnail. Scripts, archives and tray
    /// files have neither, and a damaged or locked package would only fail again (until a rescan clears it).
    /// Placement problems such as "too deep" don't matter here.
    /// </summary>
    public bool IsReadablePackage =>
        File.Kind == Core.Files.FileKind.Package
        && (File.Problems & (Core.Scanning.FileProblems.Corrupt | Core.Scanning.FileProblems.EmptyFile | Core.Scanning.FileProblems.Unreadable)) == 0;

    /// <summary>
    /// Drops the extension and the creator prefix, turns separators into spaces and splits camelCase words.
    /// Falls back to the file name if nothing is left.
    /// </summary>
    internal static string ReadableName(string fileName, CreatorMatch? creator)
    {
        var dot = fileName.LastIndexOf('.');
        var name = dot > 0 ? fileName[..dot] : fileName;

        if (creator is not null)
        {
            var at = name.IndexOf(creator.Name, StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && at <= 1) // "simsTrouble_…" or "[simsTrouble] …"
            {
                name = name[(at + creator.Name.Length)..].TrimStart(']', ')', '_', '-', ' ');
            }
        }

        var text = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c is '_' or '-' or '+')
            {
                c = ' ';
            }

            // "WavyBob" → "Wavy Bob": a capital after a lower-case letter starts a new word.
            if (i > 0 && char.IsUpper(c) && char.IsLower(name[i - 1]))
            {
                text.Append(' ');
            }

            if (c != ' ' || (text.Length > 0 && text[^1] != ' '))
            {
                text.Append(c);
            }
        }

        var result = text.ToString().Trim();
        return result.Length > 0 ? result : fileName;
    }
}
