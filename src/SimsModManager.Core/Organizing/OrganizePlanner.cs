using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Creators;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// Decides where every file goes for a folder template, and builds the journal batch that puts it there. It decides
/// everything, final names included, and only reads the disk (names taken, folders present). Every plan is checked
/// by <see cref="PlanValidator"/> before it is returned.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Packages go where the template says, no deeper than Resource.cfg allows.</item>
/// <item>A script the game already loads (at most one folder under Mods) stays where it is: script mods often
/// keep settings next to their scripts (MCCC's mc_settings.cfg), and moving only the script would lose them. A
/// script too deep to load goes to "Script Mods – {Creator}", one level under Mods. Either way a package named
/// like the script, in the same folder, stays with it.</item>
/// <item>Tray files go to Tray. Archives, readmes, Resource.cfg and files we can't read stay where they are.</item>
/// <item>A file already in its folder stays, keeping its name, so organizing twice changes nothing.</item>
/// <item>Names already taken get " (2)", " (3)"… Every file present now counts as taken, even one that moves away
/// in the same plan: then the steps never depend on each other's order.</item>
/// </list>
/// </remarks>
public static class OrganizePlanner
{
    private const string Mods = "Mods";
    private const string Tray = "Tray";
    private const FileProblems CantMove = FileProblems.Corrupt | FileProblems.Unreadable | FileProblems.EmptyFile;

    public static OrganizePlan Plan(GamePaths paths, IReadOnlyList<OrganizeItem> items, OrganizeOptions options)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Plan(items, options, PlanDisk.For(paths));
    }

    internal static OrganizePlan Plan(IReadOnlyList<OrganizeItem> items, OrganizeOptions options, PlanDisk disk)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);

        // A file in a locked folder is locked even if whoever built the items didn't say so.
        if (!options.Locks.IsEmpty)
        {
            items = [.. items.Select(i => !i.Locked && options.Locks.FolderHolding(i.RelativePath) is not null ? i with { Locked = true } : i)];
        }

        var context = new Context(items, options, disk);
        var order = Enumerable.Range(0, items.Count).OrderBy(i => items[i].RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        var pairs = ScriptPairs(items);
        var paired = pairs.Values.ToHashSet();

        // Scripts first, so the package named like each one goes with it.
        foreach (var i in order.Where(i => items[i].Kind == FileKind.Script))
        {
            PlanScript(context, i, pairs.TryGetValue(i, out var package) ? package : null);
        }

        foreach (var i in order.Where(i => items[i].Kind != FileKind.Script && !paired.Contains(i)))
        {
            PlanFile(context, i);
        }

        var folders = new FolderSteps(disk.DirectoryExists);
        foreach (var move in context.Moves)
        {
            folders.Ensure(Path.GetDirectoryName(move.To));
        }

        IReadOnlyList<string> trashed = options.RemoveUnneeded ? Unneeded(items, options.Locks) : [];
        IReadOnlyList<string> emptyNow = options.RemoveUnneeded ? disk.EmptyFolders?.Invoke() ?? [] : [];
        var removedFolders = EmptiedFolders(items, context.Moves, trashed, emptyNow, options.Locks).ToList();
        List<PlannedStep> steps =
        [
            .. folders.Steps,
            .. context.Moves.Select(m => new PlannedStep(StepAction.Move, m.From, m.To)),
            .. trashed.Select(path => new PlannedStep(StepAction.Trash, path)),
            .. removedFolders.Select(f => new PlannedStep(StepAction.DeleteDirectoryIfEmpty, f)),
        ];
        var count = context.Moves.Count;
        var description = $"Organized {(count == 1 ? "1 file" : $"{count:N0} files")} ({options.Template.DisplayName})"
            + (trashed.Count == 0 ? "" : $", {(trashed.Count == 1 ? "1 unneeded file" : $"{trashed.Count:N0} unneeded files")} to the trash");
        var operation = new OperationPlan(OperationKind.Organize, description, steps);
        var violations = PlanValidator.Validate(items, steps, options.MaxPackageDepth, disk, options.Locks, allowUnneededTrash: options.RemoveUnneeded);
        return new OrganizePlan(operation, context.Moves, violations) { Trashed = trashed, RemovedFolders = removedFolders };
    }

    private static void PlanScript(Context context, int index, int? package)
    {
        var script = context.Items[index];
        if (!CanMove(script) || (package is { } p && !CanMove(context.Items[p])))
        {
            return; // a script and its package stay together, so if one can't move, neither does
        }

        // Only a script the game can't load is moved; its package is in the same folder, so it stays too. With a
        // Resource.cfg that allows no folders, the script's package couldn't stay one folder down, so it is not left.
        if (FolderDepth(script) <= Math.Min(ResourceCfg.MaxScriptDepth, context.MaxDepth))
        {
            return;
        }

        var folder = context.MaxDepth >= 1 ? Path.Combine(Mods, ScriptFolder(context, script)) : Mods;

        if (package is not { } pair)
        {
            var (target, renamed) = context.FreeName(folder, [Path.GetFileName(script.RelativePath)]);
            context.Add(script, target[0], MoveReason.ScriptFolder, renamed);
            return;
        }

        var partner = context.Items[pair];
        var (targets, pairRenamed) = context.FreeName(folder, [Path.GetFileName(script.RelativePath), Path.GetFileName(partner.RelativePath)]);
        context.Add(script, targets[0], MoveReason.ScriptFolder, pairRenamed);
        context.Add(partner, targets[1], MoveReason.KeptWithScript, pairRenamed);
    }

    private static void PlanFile(Context context, int index)
    {
        var item = context.Items[index];
        var name = Path.GetFileName(item.RelativePath);
        if (item.Locked)
        {
            return;
        }

        if (item.Kind == FileKind.TrayItem && context.Options.MoveTrayFiles)
        {
            // Never renamed: a tray file's name links it to the household's other files, and a name clash in Tray
            // almost always means the same item is there already.
            var target = Path.Combine(Tray, name);
            if (!context.IsTaken(target))
            {
                context.Take(target);
                context.Add(item, target, MoveReason.Tray, renamed: false);
            }

            return;
        }

        if (item.Kind != FileKind.Package || !CanMove(item))
        {
            return;
        }

        var values = context.ValuesOf(item);
        if (context.Options.Categories.OwnFolderFor(context.CategoryOf(item)) is { } own)
        {
            PlanIntoOwnFolder(context, item, values, own);
            return;
        }

        var levels = context.Options.Template.Render(values).Take(context.MaxDepth);
        var folder = Path.Combine([Mods, .. levels]);
        if (!IsIn(item, folder))
        {
            var (targets, renamed) = context.FreeName(folder, [name]);
            context.Add(item, targets[0], MoveReason.Template, renamed);
        }
    }

    /// <summary>
    /// A category's own folder (Feature F): a file already anywhere in it stays (unless it sits in a deeper own folder
    /// of another category, such as Hair's <c>CC\Hair</c> inside Create-a-Sim's <c>CC</c>); others go into it, with
    /// the template's subcategory level (for a category's folder) and creator level inside, when the template has them.
    /// </summary>
    private static void PlanIntoOwnFolder(Context context, OrganizeItem item, FolderValues values, OwnFolder own)
    {
        var current = Path.GetDirectoryName(item.RelativePath) ?? "";
        var holder = context.Options.Categories.OwnFolders
            .Where(f => string.Equals(current, f, StringComparison.OrdinalIgnoreCase) || current.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .MaxBy(f => f.Length);
        if (string.Equals(holder, own.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var tokens = context.Options.Template.Tokens;
        List<string> levels = [.. own.Path.Split(Path.DirectorySeparatorChar)];
        if (!own.IsSubcategory && tokens.Contains(FolderToken.Subcategory) && values.Subcategory is { } subcategory)
        {
            levels.Add(subcategory);
        }

        if (tokens.Contains(FolderToken.Creator) && values.Creator is { } creator)
        {
            levels.Add(creator);
        }

        var folder = Path.Combine([Mods, .. levels.Take(context.MaxDepth)]);
        if (!IsIn(item, folder))
        {
            var (targets, renamed) = context.FreeName(folder, [Path.GetFileName(item.RelativePath)]);
            context.Add(item, targets[0], MoveReason.OwnFolder, renamed);
        }
    }

    /// <summary>
    /// "Script Mods – PixelPeach", or "Script Mods" without a creator or for a template that ignores creators. The
    /// script category's name, so a rename ("Scripts") applies here too.
    /// </summary>
    private static string ScriptFolder(Context context, OrganizeItem script)
    {
        var name = context.Options.Categories.FolderOf(Category.ScriptMod);
        return context.Options.Template.Tokens.Contains(FolderToken.Creator) && context.CreatorOf(script) is { } creator
            ? FolderNameSanitizer.Sanitize($"{name} – {creator}") ?? name
            : name;
    }

    /// <summary>A locked file stays, and so does a file organize couldn't read: moving it would only hide the problem.</summary>
    private static bool CanMove(OrganizeItem item) =>
        !item.Locked &&
        (item.Problems & CantMove) == 0 && item.Classification.Category != Category.Corrupt;

    /// <summary>Folders between Mods and the file: 0 for a file right in Mods.</summary>
    private static int FolderDepth(OrganizeItem item) => item.RelativePath.Count(c => c == Path.DirectorySeparatorChar);

    private static bool IsIn(OrganizeItem item, string folder) =>
        string.Equals(Path.GetDirectoryName(ModsPath(item.RelativePath)), folder, StringComparison.OrdinalIgnoreCase);

    internal static string ModsPath(string relativePath) => Path.Combine(Mods, relativePath);

    /// <summary>"Mods\a\b" → "a\b" (anything else, such as a Tray path, gives "").</summary>
    internal static string RelativeToMods(string modsPath) =>
        modsPath.StartsWith(Mods + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? modsPath[(Mods.Length + 1)..] : "";

    /// <summary>Script index → the index of the package with the same name in the same folder.</summary>
    internal static Dictionary<int, int> ScriptPairs(IReadOnlyList<OrganizeItem> items)
    {
        var packages = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Kind == FileKind.Package)
            {
                packages.TryAdd(PairKey(items[i].RelativePath), i);
            }
        }

        var pairs = new Dictionary<int, int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Kind == FileKind.Script && packages.TryGetValue(PairKey(items[i].RelativePath), out var package))
            {
                pairs[i] = package;
            }
        }

        return pairs;
    }

    private static string PairKey(string relativePath) =>
        Path.Combine(Path.GetDirectoryName(relativePath) ?? "", Path.GetFileNameWithoutExtension(relativePath));

    /// <summary>
    /// The unneeded files "Remove unneeded files" sends to the trash (root-relative): readmes, pictures, links
    /// (<see cref="FileKind.Junk"/>) in Mods. Not locked ones, and none in a folder with a script mod: its settings can be
    /// a .txt or an .ini the mod reads.
    /// </summary>
    internal static IReadOnlyList<string> Unneeded(IReadOnlyList<OrganizeItem> items, LockSet locks)
    {
        var scriptFolders = items.Where(i => i.Kind == FileKind.Script)
            .Select(i => Path.GetDirectoryName(i.RelativePath) ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. items
            .Where(i => i.Kind == FileKind.Junk && !i.Locked && locks.FolderHolding(i.RelativePath) is null
                && !scriptFolders.Contains(Path.GetDirectoryName(i.RelativePath) ?? ""))
            .Select(i => ModsPath(i.RelativePath))
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    // Folders the plan leaves with no library file (moved or trashed away), and, with "Remove unneeded files", folders
    // empty already (taken as they are: their parents are already in that list if they are empty too). Deepest first, so
    // a folder is tried after the ones inside it; the step removes only a really empty folder. Locked folders stay.
    private static IEnumerable<string> EmptiedFolders(
        IReadOnlyList<OrganizeItem> items, IReadOnlyList<OrganizeMove> moves, IReadOnlyList<string> trashed, IReadOnlyList<string> emptyNow, LockSet locks)
    {
        var moved = moves.ToDictionary(m => m.From, m => m.To, StringComparer.OrdinalIgnoreCase);
        var gone = trashed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(i => !gone.Contains(ModsPath(i.RelativePath))))
        {
            var path = moved.TryGetValue(ModsPath(item.RelativePath), out var to) ? to : ModsPath(item.RelativePath);
            var folder = Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(folder) && occupied.Add(folder))
            {
                folder = Path.GetDirectoryName(folder);
            }
        }

        var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in emptyNow.Where(f => locks.FolderLocking(RelativeToMods(f)) is null))
        {
            emptied.Add(folder);
        }

        foreach (var from in moves.Select(m => m.From).Concat(trashed))
        {
            for (var folder = Path.GetDirectoryName(from); folder is not null && folder.Contains(Path.DirectorySeparatorChar); folder = Path.GetDirectoryName(folder))
            {
                // A locked folder stays even when it ends up empty: the user keeps it on purpose.
                if (!occupied.Contains(folder) && locks.FolderLocking(RelativeToMods(folder)) is null)
                {
                    emptied.Add(folder);
                }
            }
        }

        return emptied
            .OrderByDescending(f => f.Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The state of one planning run.</summary>
    private sealed class Context(IReadOnlyList<OrganizeItem> items, OrganizeOptions options, PlanDisk disk)
    {
        private readonly HashSet<string> _taken = new(items.Select(i => ModsPath(i.RelativePath)), StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _spellings = Spellings(items);

        public IReadOnlyList<OrganizeItem> Items { get; } = items;

        public OrganizeOptions Options { get; } = options;

        public int MaxDepth { get; } = Math.Max(0, options.MaxPackageDepth);

        public List<OrganizeMove> Moves { get; } = [];

        public string? CreatorOf(OrganizeItem item) =>
            item.Creator is { } creator && _spellings.TryGetValue(CreatorNames.KeyOf(creator), out var spelling) ? spelling : null;

        /// <summary>The category the file is sorted by: what the user assigned (Feature D), or what was detected.</summary>
        public CategoryKey CategoryOf(OrganizeItem item) =>
            Options.Categories.Resolve(item.Assigned, item.Classification.Category, item.Classification.CasSubcategory);

        public FolderValues ValuesOf(OrganizeItem item) => Options.Categories.ValuesFor(
            CategoryOf(item),
            CreatorOf(item) ?? (Options.UnknownCreatorFolder ? FolderNames.UnknownCreator : null));

        public bool IsTaken(string path) => _taken.Contains(path) || disk.FileExists(path) || disk.DirectoryExists(path);

        public void Take(string path) => _taken.Add(path);

        /// <summary>
        /// Paths in <paramref name="folder"/> for <paramref name="names"/>, all with the same number when any is
        /// taken ("physics (2).ts4script" and "physics (2).package"), and reserved for this plan.
        /// </summary>
        public (string[] Paths, bool Renamed) FreeName(string folder, string[] names)
        {
            for (var n = 1; ; n++)
            {
                var paths = names.Select(name => Path.Combine(folder, n == 1 ? name : Numbered(name, n))).ToArray();
                if (!paths.Any(IsTaken))
                {
                    foreach (var path in paths)
                    {
                        Take(path);
                    }

                    return (paths, n > 1);
                }
            }
        }

        public void Add(OrganizeItem item, string target, MoveReason reason, bool renamed) =>
            Moves.Add(new OrganizeMove(item, ModsPath(item.RelativePath), target, reason, renamed));

        private static string Numbered(string name, int n) =>
            $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";

        /// <summary>One spelling per creator (Windows folders ignore case): the most common, then the first in order.</summary>
        private static Dictionary<string, string> Spellings(IReadOnlyList<OrganizeItem> items) =>
            items.Select(i => i.Creator?.Trim()).OfType<string>().Where(c => c.Length > 0)
                .GroupBy(CreatorNames.KeyOf, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => g.GroupBy(c => c, StringComparer.Ordinal).OrderByDescending(s => s.Count()).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key,
                    StringComparer.Ordinal);
    }
}
