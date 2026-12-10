using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;
using static SimsModManager.Core.Tests.Organizing.PlanWorld;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>
/// Property-style tests: for many random messy libraries (seeded, so a failure is reproducible by its seed) and random
/// options, every plan keeps the rules, moves only what it may, and is stable: planning again after applying it
/// changes nothing. A failure prints the seed; add it to <see cref="Seeds"/> as a regression case.
/// </summary>
public sealed class OrganizePropertyTests
{
    private static readonly string[] Folders =
    [
        "new stuff dec", "hair stuff", "SCRIPTS!!", "old", "CC", "downloads", "Pierisim_OAK_HOUSE", "LC - Coastal",
        "Create-a-Sim", "Build-Buy", "Script Mods", "Tray", "a.b", "Мишка", "x y z",
    ];

    private static readonly string?[] Creators =
    [
        null, null, "simsTrouble", "SIMSTROUBLE", "simstrouble", "PixelPeach", "Velvet CC", "Pierisim", "Мишка",
        "Pixel:Peach?", "CON", "...", "LC", "a very long creator name that goes on and on and on and on and on",
    ];

    private static readonly string[] Names = ["heels", "hair", "sofa", "physics", "top", "mc_cmd_center", "lamp", "bob"];

    private const int SeedCount = 300;

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, SeedCount)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void EveryPlan_KeepsTheRules_AndIsStable(int seed)
    {
        var random = new Random(seed);
        var world = new PlanWorld(RandomLibrary(random), RandomStrayFiles(random));
        var options = RandomOptions(random);
        var before = world.Items.ToList();

        var plan = world.Plan(options);

        Assert.True(plan.Violations.Count == 0, $"seed {seed}: {string.Join("; ", plan.Violations.Select(v => v.Message))}");
        Assert.Equal(plan.Moves.Count, plan.Operation.FileCount);
        Assert.All(plan.Moves, m => Assert.True(MayMove(m.Item, options), $"seed {seed}: {m.From} shouldn't move"));
        Assert.Equal(plan.Moves.Count, plan.Moves.Select(m => m.To).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(plan.Operation.Steps, world.Plan(options).Operation.Steps); // deterministic

        world.Apply(plan);
        var trayMoves = plan.Moves.Count(m => m.Reason == MoveReason.Tray);
        Assert.Equal(before.Count - trayMoves, world.Items.Count); // nothing lost: only tray files leave the library
        Assert.All(world.Items.Where(i => i.Kind == FileKind.Script && MayMove(i, options)),
            s => Assert.True(Depth(s) <= 1, $"seed {seed}: {s.RelativePath} too deep"));

        var again = world.Plan(options);
        Assert.True(again.Operation.Steps.Count == 0, $"seed {seed}: planning again moves {string.Join(", ", again.Moves.Select(m => m.From))}");
    }

    /// <summary>The random libraries are only worth something if they reach the hard cases; this checks that they do.</summary>
    [Fact]
    public void TheRandomLibraries_CoverTheHardCases()
    {
        var plans = Enumerable.Range(1, SeedCount).Select(seed =>
        {
            var random = new Random(seed);
            var world = new PlanWorld(RandomLibrary(random), RandomStrayFiles(random));
            return world.Plan(RandomOptions(random));
        }).ToList();

        Assert.Contains(plans, p => p.RenamedCount > 0);
        Assert.Contains(plans, p => p.Moves.Any(m => m.Reason == MoveReason.KeptWithScript && m.Renamed));
        Assert.Contains(plans, p => p.Moves.Any(m => m.Reason == MoveReason.Tray));
        Assert.Contains(plans, p => p.Moves.Any(m => m.Reason == MoveReason.ScriptFolder && m.From.Count(c => c == '\\') > 2));
        Assert.Contains(plans, p => p.Operation.Steps.Any(s => s.Action == StepAction.DeleteDirectoryIfEmpty));
        Assert.Contains(plans, p => p.Moves.Any(m => m.To.Count(c => c == '\\') == 5)); // the deepest the cfg allows
    }

    private static bool MayMove(OrganizeItem item, OrganizeOptions options) =>
        (item.Problems & (FileProblems.Corrupt | FileProblems.Unreadable | FileProblems.EmptyFile)) == 0
        && item.Classification.Category != Category.Corrupt
        && item.Kind switch
        {
            FileKind.Package or FileKind.Script => true,
            FileKind.TrayItem => options.MoveTrayFiles,
            _ => false,
        };

    private static int Depth(OrganizeItem item) => item.RelativePath.Count(c => c == Path.DirectorySeparatorChar);

    private static OrganizeOptions RandomOptions(Random random)
    {
        FolderTemplate[] templates =
        [
            .. FolderTemplate.BuiltIn,
            FolderTemplate.Parse("CC/{Creator} Stuff/{Category}/{Subcategory}"),
            FolderTemplate.Parse("{Subcategory}"),
            FolderTemplate.Parse("Mods/"),
        ];
        return new OrganizeOptions(
            templates[random.Next(templates.Length)],
            MaxPackageDepth: random.Next(0, 6),
            UnknownCreatorFolder: random.Next(2) == 0,
            MoveTrayFiles: random.Next(2) == 0);
    }

    private static List<OrganizeItem> RandomLibrary(Random random)
    {
        var items = new Dictionary<string, OrganizeItem>(StringComparer.OrdinalIgnoreCase);
        void Add(OrganizeItem item) => items.TryAdd(item.RelativePath, item);

        items["Resource.cfg"] = Other("Resource.cfg", FileKind.Config, Category.Config);
        for (var n = random.Next(5, 60); n > 0; n--)
        {
            var folder = RandomFolder(random);
            var name = Names[random.Next(Names.Length)] + (random.Next(3) == 0 ? "" : random.Next(5).ToString(System.Globalization.CultureInfo.InvariantCulture));
            var creator = Creators[random.Next(Creators.Length)];
            var problems = random.Next(12) switch
            {
                0 => FileProblems.Corrupt,
                1 => FileProblems.Unreadable,
                _ => FileProblems.None,
            };

            switch (random.Next(10))
            {
                case 0 or 1: // a script, usually with its package
                    Add(new OrganizeItem(Path.Combine(folder, name + ".ts4script"), FileKind.Script, FileClassification.Of(Category.ScriptMod), problems, creator));
                    if (random.Next(3) > 0)
                    {
                        Add(Package(Path.Combine(folder, name + ".package"), Category.Tuning, creator));
                    }

                    break;
                case 2:
                    Add(Other(Path.Combine(folder, $"0x{random.Next(4)}!0x9.trayitem"), FileKind.TrayItem, Category.TrayItem));
                    break;
                case 3:
                    Add(random.Next(2) == 0
                        ? Other(Path.Combine(folder, name + ".zip"), FileKind.Archive, Category.Archive)
                        : Other(Path.Combine(folder, "readme.txt"), FileKind.Junk, Category.Junk));
                    break;
                default:
                    var category = (Category)random.Next(0, 6); // Unknown … PoseAnimation
                    var sub = category == Category.CreateASim ? (CasSubcategory?)random.Next(0, 14) : null;
                    Add(new OrganizeItem(Path.Combine(folder, name + ".package"), FileKind.Package, new FileClassification(category, sub, ClassificationHints.None), problems, creator));
                    break;
            }
        }

        return [.. items.Values];
    }

    /// <summary>Files on disk the library doesn't know about: they still take their names.</summary>
    private static string[] RandomStrayFiles(Random random) =>
    [
        .. Enumerable.Range(0, random.Next(4)).Select(_ => Path.Combine("Mods", RandomFolder(random), Names[random.Next(Names.Length)] + ".package")),
        .. Enumerable.Range(0, random.Next(2)).Select(n => Path.Combine("Tray", $"0x{n}!0x9.trayitem")),
    ];

    private static string RandomFolder(Random random) =>
        Path.Combine([.. Enumerable.Range(0, random.Next(0, 8)).Select(_ => Folders[random.Next(Folders.Length)])]);
}
