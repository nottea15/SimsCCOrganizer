using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Problems;

/// <summary>
/// Plans the Problems screen's "Fix all" batches. Pure apart from reading the disk for free names, like the other
/// planners: every target is decided here, so the journal never picks a name. Each move plan is checked by
/// <see cref="PlanValidator"/>, the same second opinion that guards Organize.
/// </summary>
public static class ProblemFixer
{
    /// <summary>
    /// Script mods more than one folder deep move up to the first folder inside Mods they're in ("Mods\SCRIPTS\old\x"
    /// → "Mods\SCRIPTS\x"), with their same-named package (the pair stays together, renamed together if the name is
    /// taken) and the settings files (.cfg) beside them, which keep their names because scripts look them up by name.
    /// </summary>
    public static FixPlan ScriptsUp(GamePaths paths, IReadOnlyList<IndexedFile> library, int maxPackageDepth)
    {
        var live = library.Where(f => !f.Disabled).ToList();
        var scripts = live.Where(f => (f.Problems & FileProblems.ScriptTooDeep) != 0).OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase);
        var names = new Names(paths);
        var moves = new List<FixMove>();
        var moved = new HashSet<long>();

        foreach (var script in scripts)
        {
            var folder = Mods(script.RelativePath.Split('\\')[0]);
            var sourceFolder = Path.GetDirectoryName(Mods(script.RelativePath)) ?? "";
            var partner = live.FirstOrDefault(f => f.Kind == FileKind.Package && !moved.Contains(f.Id)
                && SameFolder(f, sourceFolder) && SameStem(f.RelativePath, script.RelativePath));

            // Its settings files go along under their own names (the mod looks for them by name). Resource.cfg is the
            // game's, never moved. If one of them can't keep its name there, the whole group stays: a script that
            // loads without its settings is worse than one that doesn't load, and the card keeps showing it.
            var configs = live.Where(f => f.Kind == FileKind.Config && !moved.Contains(f.Id) && SameFolder(f, sourceFolder)
                && !string.Equals(Path.GetFileName(f.RelativePath), ResourceCfgName, StringComparison.OrdinalIgnoreCase)).ToList();
            var configTargets = configs.Select(c => Path.Combine(folder, Path.GetFileName(c.RelativePath))).ToList();
            if (!configTargets.All(names.IsFree))
            {
                continue;
            }

            var group = partner is null ? [script] : new[] { script, partner };
            var targets = names.Free(folder, [.. group.Select(f => Path.GetFileName(f.RelativePath))]);
            for (var i = 0; i < group.Length; i++)
            {
                moves.Add(new FixMove(Mods(group[i].RelativePath), targets[i]));
                moved.Add(group[i].Id);
            }

            for (var i = 0; i < configs.Count; i++)
            {
                names.TryTake(configTargets[i]);
                moves.Add(new FixMove(Mods(configs[i].RelativePath), configTargets[i]));
                moved.Add(configs[i].Id);
            }
        }

        return Build(paths, live, moves, maxPackageDepth, folders: null,
            Describe(moves.Count(m => m.From.EndsWith(".ts4script", StringComparison.OrdinalIgnoreCase)), "script mod", "script mods", "Moved {0} up"));
    }

    /// <summary>
    /// Packages deeper than Resource.cfg allows move up to the deepest folder it still loads ("a\b\c\d\e\f\x" →
    /// "a\b\c\d\e\x" at depth 5). A package with a same-named script is left to <see cref="ScriptsUp"/>, which moves the pair.
    /// </summary>
    public static FixPlan PackagesUp(GamePaths paths, IReadOnlyList<IndexedFile> library, int maxPackageDepth)
    {
        var live = library.Where(f => !f.Disabled).ToList();
        var names = new Names(paths);
        var moves = new List<FixMove>();
        var depth = KnownDepth(maxPackageDepth);

        foreach (var package in live.Where(f => (f.Problems & FileProblems.PackageTooDeep) != 0).OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            var sourceFolder = Path.GetDirectoryName(Mods(package.RelativePath)) ?? "";
            if (live.Any(f => f.Kind == FileKind.Script && SameFolder(f, sourceFolder) && SameStem(f.RelativePath, package.RelativePath)))
            {
                continue;
            }

            var folder = Mods(string.Join('\\', package.RelativePath.Split('\\').SkipLast(1).Take(depth)));
            moves.Add(new FixMove(Mods(package.RelativePath), names.Free(folder.TrimEnd('\\'), [Path.GetFileName(package.RelativePath)])[0]));
        }

        return Build(paths, live, moves, maxPackageDepth, folders: null, Describe(moves.Count, "package", "packages", "Moved {0} up"));
    }

    /// <summary>
    /// Tray files found in Mods go to Tray, where the game's gallery reads them. Never renamed (a tray file's name ties
    /// it to the other files of its household or lot); one whose name is taken in Tray stays put.
    /// </summary>
    public static FixPlan TrayFiles(GamePaths paths, IReadOnlyList<IndexedFile> library, int maxPackageDepth)
    {
        var live = library.Where(f => !f.Disabled).ToList();
        var names = new Names(paths);
        var folders = FolderSteps.OnDisk(paths);
        var moves = new List<FixMove>();

        foreach (var tray in live.Where(f => (f.Problems & FileProblems.TrayFileInMods) != 0).OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            if (names.TryTake(Path.Combine("Tray", Path.GetFileName(tray.RelativePath))) is { } target)
            {
                folders.Ensure("Tray");
                moves.Add(new FixMove(Mods(tray.RelativePath), target));
            }
        }

        return Build(paths, live, moves, maxPackageDepth, folders, Describe(moves.Count, "tray file", "tray files", "Moved {0} to Tray"));
    }

    /// <summary>Damaged and empty packages go to the app's trash. Unreadable ones never do: nothing is known to be wrong with them.</summary>
    public static OperationPlan TrashDamaged(IReadOnlyList<IndexedFile> library)
    {
        var damaged = Damaged(library);
        var steps = damaged.Select(f => new PlannedStep(StepAction.Trash, GamePaths.RootRelative(f.RelativePath, f.Disabled))).ToList();
        return new OperationPlan(OperationKind.Trash, Describe(damaged.Count, "damaged file", "damaged files", "Moved {0} to the trash"), steps);
    }

    /// <summary>The files <see cref="TrashDamaged"/> takes: damaged or empty, and not merely unreadable right now.</summary>
    public static IReadOnlyList<IndexedFile> Damaged(IReadOnlyList<IndexedFile> library) =>
        [.. library.Where(f => (f.Problems & (FileProblems.Corrupt | FileProblems.EmptyFile)) != 0 && (f.Problems & FileProblems.Unreadable) == 0)
            .OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)];

    private static FixPlan Build(
        GamePaths paths, IReadOnlyList<IndexedFile> live, List<FixMove> moves, int maxPackageDepth, FolderSteps? folders, string description)
    {
        List<PlannedStep> steps = [.. folders?.Steps ?? [], .. moves.Select(m => new PlannedStep(StepAction.Move, m.From, m.To))];
        var items = live.Select(f => new OrganizeItem(f.RelativePath, f.Kind, f.Classification, f.Problems, Creator: null)).ToList();
        var violations = PlanValidator.Validate(paths, items, steps, KnownDepth(maxPackageDepth));
        return new FixPlan(new OperationPlan(OperationKind.FixProblems, description, steps), moves, violations);
    }

    private static string Mods(string relativePath) => relativePath.Length == 0 ? "Mods" : Path.Combine("Mods", relativePath);

    private static bool SameFolder(IndexedFile file, string folder) =>
        string.Equals(Path.GetDirectoryName(Mods(file.RelativePath)), folder, StringComparison.OrdinalIgnoreCase);

    private static bool SameStem(string a, string b) =>
        string.Equals(Path.GetFileNameWithoutExtension(a), Path.GetFileNameWithoutExtension(b), StringComparison.OrdinalIgnoreCase);

    private static string Describe(int count, string one, string many, string pattern) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, count == 1 ? $"1 {one}" : $"{count:N0} {many}");

    private const string ResourceCfgName = "Resource.cfg";

    /// <summary>-1 means the last scan couldn't read Resource.cfg: assume the game's default, never "the Mods root".</summary>
    private static int KnownDepth(int maxPackageDepth) => maxPackageDepth >= 0 ? maxPackageDepth : ResourceCfg.DefaultMaxPackageDepth;

    /// <summary>Root-relative names taken on disk or earlier in the plan.</summary>
    private sealed class Names(GamePaths paths)
    {
        private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase);

        public bool IsFree(string path) => !IsTaken(path);

        private bool IsTaken(string path) =>
            _taken.Contains(path) || File.Exists(Path.Combine(paths.Root, path)) || Directory.Exists(Path.Combine(paths.Root, path));

        public string? TryTake(string path)
        {
            if (IsTaken(path))
            {
                return null;
            }

            _taken.Add(path);
            return path;
        }

        /// <summary>The names in <paramref name="folder"/>, all with the same " (n)" suffix if any of them is taken, so a
        /// script and its package keep matching names.</summary>
        public string[] Free(string folder, string[] fileNames)
        {
            for (var n = 1; ; n++)
            {
                var candidates = fileNames.Select(name => Path.Combine(folder, n == 1 ? name
                    : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}")).ToArray();
                if (!candidates.Any(IsTaken))
                {
                    _taken.UnionWith(candidates);
                    return candidates;
                }
            }
        }
    }
}
