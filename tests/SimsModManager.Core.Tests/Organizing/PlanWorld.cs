using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>
/// A pretend Sims 4 folder for planner tests: a set of root-relative file paths ("Mods\a.package", "Tray\x.trayitem")
/// and folders. Plans can be applied to it, so a test can plan again on the result.
/// </summary>
internal sealed class PlanWorld
{
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase) { "", "Mods" }; // "" is the Sims 4 folder itself

    public PlanWorld(IEnumerable<OrganizeItem> items, params string[] otherFiles)
    {
        Items = [.. items];
        foreach (var path in Items.Select(i => Mods(i.RelativePath)).Concat(otherFiles))
        {
            AddFile(path);
        }
    }

    public List<OrganizeItem> Items { get; private set; }

    public PlanDisk Disk => new(_files.Contains, _folders.Contains);

    public bool HasFile(string rootRelative) => _files.Contains(rootRelative);

    public bool HasFolder(string rootRelative) => _folders.Contains(rootRelative);

    public static string Mods(string relative) => Path.Combine("Mods", relative);

    public static OrganizeItem Package(string path, Category category = Category.BuildBuy, string? creator = null, CasSubcategory? sub = null) =>
        new(path, FileKind.Package, new FileClassification(category, sub, ClassificationHints.None), FileProblems.None, creator);

    public static OrganizeItem Script(string path, string? creator = null) =>
        new(path, FileKind.Script, FileClassification.Of(Category.ScriptMod), FileProblems.None, creator);

    public static OrganizeItem Other(string path, FileKind kind, Category category) =>
        new(path, kind, FileClassification.Of(category), FileProblems.None, null);

    public OrganizePlan Plan(OrganizeOptions options) => OrganizePlanner.Plan(Items, options, Disk);

    /// <summary>Runs the plan's steps on the pretend disk, and moves the items with their files.</summary>
    public void Apply(OrganizePlan plan)
    {
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in plan.Operation.Steps)
        {
            switch (step.Action)
            {
                case StepAction.CreateDirectory:
                    Assert.True(_folders.Contains(Path.GetDirectoryName(step.Source) ?? ""), $"parent of {step.Source}");
                    _folders.Add(step.Source);
                    break;
                case StepAction.DeleteDirectoryIfEmpty:
                    if (!_files.Any(f => f.StartsWith(step.Source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        && !_folders.Any(d => d.StartsWith(step.Source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    {
                        _folders.Remove(step.Source);
                    }

                    break;
                case StepAction.Move:
                    var target = step.Target ?? throw new InvalidOperationException("a move without a target");
                    Assert.True(_files.Remove(step.Source), $"moving {step.Source}, which isn't there");
                    Assert.True(_folders.Contains(Path.GetDirectoryName(target) ?? ""), $"folder for {target}");
                    Assert.True(_files.Add(target), $"{target} is taken");
                    moved[step.Source] = target;
                    break;
                default:
                    throw new InvalidOperationException($"organize never uses {step.Action}");
            }
        }

        var modsPrefix = "Mods" + Path.DirectorySeparatorChar;
        Items = [.. Items
            .Select(i => moved.TryGetValue(Mods(i.RelativePath), out var to) ? (Item: i, Path: to) : (Item: i, Path: Mods(i.RelativePath)))
            .Where(x => x.Path.StartsWith(modsPrefix, StringComparison.OrdinalIgnoreCase)) // tray files leave the library
            .Select(x => x.Item with { RelativePath = x.Path[modsPrefix.Length..] })];
    }

    private void AddFile(string path)
    {
        _files.Add(path);
        for (var folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            _folders.Add(folder);
        }
    }
}
