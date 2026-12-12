using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;
using SimsModManager.Core.Operations;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// Checks an organize batch against the rules the game and the journal need (<see cref="PlanRule"/>), by replaying
/// its steps over the library: where every file ends up, and what the steps assume exists. It shares no logic with
/// <see cref="OrganizePlanner"/> on purpose: it is the second opinion that keeps a planner bug from moving files.
/// It judges what the plan does, so a file that is too deep and isn't moved is not the plan's fault.
/// </summary>
public static class PlanValidator
{
    public static IReadOnlyList<PlanViolation> Validate(
        GamePaths paths, IReadOnlyList<OrganizeItem> items, IReadOnlyList<PlannedStep> steps, int maxPackageDepth, LockSet? locks = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Validate(items, steps, maxPackageDepth, PlanDisk.For(paths), locks);
    }

    /// <summary>
    /// <paramref name="locks"/> is checked on its own as well as through each item's <see cref="OrganizeItem.Locked"/>,
    /// so a file locked by its folder is protected even if the items were built without the locks.
    /// </summary>
    internal static IReadOnlyList<PlanViolation> Validate(
        IReadOnlyList<OrganizeItem> items, IReadOnlyList<PlannedStep> steps, int maxPackageDepth, PlanDisk disk, LockSet? locks = null,
        bool allowUnneededTrash = false)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(steps);
        locks ??= LockSet.Empty;
        var violations = new List<PlanViolation>();
        var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // where each library file is, after the steps so far
        for (var i = 0; i < items.Count; i++)
        {
            at[OrganizePlanner.ModsPath(items[i].RelativePath)] = i;
        }

        var vacated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var final = new Dictionary<int, string>(); // moved files → where they end
        var scriptFolders = items.Where(i => i.Kind == FileKind.Script) // a script mod may read a .txt or .ini next to it
            .Select(i => OrganizePlanner.ModsPath(Path.GetDirectoryName(i.RelativePath) ?? "")).ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool FolderExists(string folder) => folder.Length == 0 || created.Contains(folder) || disk.DirectoryExists(folder);

        void Add(PlanRule rule, string path, string message) => violations.Add(new PlanViolation(rule, path, message));

        foreach (var step in steps)
        {
            switch (step.Action)
            {
                case StepAction.CreateDirectory:
                    if (!IsInside(step.Source))
                    {
                        Add(PlanRule.OutsideMods, step.Source, $"“{step.Source}” is outside Mods and Tray.");
                    }
                    else if (!FolderExists(Path.GetDirectoryName(step.Source) ?? ""))
                    {
                        Add(PlanRule.MissingFolder, step.Source, $"“{step.Source}” is created before the folder it's in.");
                    }

                    created.Add(step.Source);
                    break;

                case StepAction.DeleteDirectoryIfEmpty:
                    if (!IsInside(step.Source) || !step.Source.Contains(Path.DirectorySeparatorChar))
                    {
                        Add(PlanRule.OutsideMods, step.Source, $"Organize only tidies folders inside Mods, not “{step.Source}”.");
                    }
                    else if (locks.FolderLocking(OrganizePlanner.RelativeToMods(step.Source)) is not null)
                    {
                        Add(PlanRule.Locked, step.Source, $"“{step.Source}” is locked; organize never removes it.");
                    }

                    break;

                case StepAction.Move when step.Target is { } target:
                    var source = step.Source;
                    if (string.Equals(Path.GetFileName(source), "Resource.cfg", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(PlanRule.ResourceCfg, source, "Resource.cfg tells the game how to load Mods; it is never moved.");
                        continue;
                    }

                    if (!IsUnder(source, "Mods") || !IsInside(target))
                    {
                        Add(PlanRule.OutsideMods, target, $"“{source}” → “{target}” would leave the Mods and Tray folders.");
                        continue;
                    }

                    if (!at.Remove(source, out var index))
                    {
                        Add(PlanRule.UnknownFile, source, $"“{source}” isn't in the library (moved or deleted since the scan?).");
                        continue;
                    }

                    if (items[index].Locked || locks.FolderHolding(OrganizePlanner.RelativeToMods(source)) is not null)
                    {
                        Add(PlanRule.Locked, source, $"“{source}” is locked; organize leaves it where it is.");
                    }

                    if (final.ContainsKey(index))
                    {
                        Add(PlanRule.MovedTwice, source, $"“{source}” is moved twice in one plan.");
                    }

                    vacated.Add(source);
                    if (at.ContainsKey(target) || (disk.FileExists(target) && !vacated.Contains(target)))
                    {
                        Add(PlanRule.Collision, target, $"“{target}” is taken; nothing is ever overwritten.");
                    }
                    else if (!FolderExists(Path.GetDirectoryName(target) ?? ""))
                    {
                        Add(PlanRule.MissingFolder, target, $"The folder for “{target}” doesn't exist and isn't created first.");
                    }

                    at[target] = index;
                    vacated.Remove(target);
                    final[index] = target;
                    break;

                // "Remove unneeded files": only a readme, picture or link of the library, in Mods, not locked, not moved too;
                // it goes to the app's trash, so the undo brings it back.
                case StepAction.Trash when allowUnneededTrash:
                    if (!IsUnder(step.Source, "Mods") || !at.Remove(step.Source, out var junk))
                    {
                        Add(PlanRule.UnknownFile, step.Source, $"“{step.Source}” isn't a file in Mods the library knows.");
                    }
                    else if (items[junk].Kind != FileKind.Junk)
                    {
                        Add(PlanRule.Delete, step.Source, $"Organize only removes readmes, pictures and links, not “{step.Source}”.");
                    }
                    else if (items[junk].Locked || locks.FolderHolding(OrganizePlanner.RelativeToMods(step.Source)) is not null)
                    {
                        Add(PlanRule.Locked, step.Source, $"“{step.Source}” is locked; organize leaves it where it is.");
                    }
                    else if (scriptFolders.Contains(Path.GetDirectoryName(step.Source) ?? ""))
                    {
                        Add(PlanRule.Delete, step.Source, $"“{step.Source}” is next to a script mod, which may read it.");
                    }
                    else if (final.ContainsKey(junk))
                    {
                        Add(PlanRule.MovedTwice, step.Source, $"“{step.Source}” is moved and removed in one plan.");
                    }

                    break;

                default:
                    Add(PlanRule.Delete, step.Source, $"Organize only moves files; it never deletes “{step.Source}”.");
                    break;
            }
        }

        foreach (var (index, path) in final)
        {
            CheckPlace(items[index], path, maxPackageDepth, Add);
        }

        foreach (var (script, package) in OrganizePlanner.ScriptPairs(items))
        {
            if (final.ContainsKey(script) || final.ContainsKey(package))
            {
                var scriptFolder = Path.GetDirectoryName(final.GetValueOrDefault(script) ?? OrganizePlanner.ModsPath(items[script].RelativePath));
                var packageFolder = Path.GetDirectoryName(final.GetValueOrDefault(package) ?? OrganizePlanner.ModsPath(items[package].RelativePath));
                if (!string.Equals(scriptFolder, packageFolder, StringComparison.OrdinalIgnoreCase))
                {
                    Add(PlanRule.ScriptPair, OrganizePlanner.ModsPath(items[script].RelativePath),
                        $"“{items[script].RelativePath}” and its package would end up in different folders.");
                }
            }
        }

        return violations;
    }

    private static void CheckPlace(OrganizeItem item, string path, int maxPackageDepth, Action<PlanRule, string, string> add)
    {
        var inTray = IsUnder(path, "Tray");
        if (item.Kind == FileKind.TrayItem != inTray)
        {
            add(PlanRule.Tray, path, inTray ? $"Only tray files go to Tray, not “{path}”." : $"Tray file “{path}” belongs in Tray.");
            return;
        }

        if (inTray)
        {
            return;
        }

        var depth = path.Count(c => c == Path.DirectorySeparatorChar) - 1; // "Mods\a.package" is depth 0
        if (item.Kind == FileKind.Script && depth > ResourceCfg.MaxScriptDepth)
        {
            add(PlanRule.ScriptDepth, path, $"“{path}” is {depth} folders deep; the game loads scripts at most {ResourceCfg.MaxScriptDepth} deep.");
        }
        else if (item.Kind == FileKind.Package && depth > Math.Max(0, maxPackageDepth))
        {
            add(PlanRule.PackageDepth, path, $"“{path}” is {depth} folders deep; Resource.cfg allows {Math.Max(0, maxPackageDepth)}.");
        }
    }

    /// <summary>Under Mods or Tray, as a plain relative path (no drive, no "..").</summary>
    private static bool IsInside(string path) => IsUnder(path, "Mods") || IsUnder(path, "Tray");

    private static bool IsUnder(string path, string top) =>
        !Path.IsPathRooted(path)
        && path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) is [var first, .. var rest]
        && first.Equals(top, StringComparison.OrdinalIgnoreCase)
        && !rest.Any(s => s is ".." or "." or "");
}
