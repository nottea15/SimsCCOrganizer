using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Locking;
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
        var library = RandomLibrary(random);
        var strays = RandomStrayFiles(random);
        var options = RandomOptions(random) with
        {
            Locks = RandomLocks(new Random(-seed), library),
            Categories = RandomNames(new Random(seed * 31)),
            RemoveUnneeded = new Random(seed * 13).Next(2) == 0,
        };
        library = Assign(new Random(seed * 7), library, options.Categories);
        var world = new PlanWorld(library, strays);
        var before = world.Items.ToList();

        var plan = world.Plan(options);

        Assert.True(plan.Violations.Count == 0, $"seed {seed}: {string.Join("; ", plan.Violations.Select(v => v.Message))}");
        Assert.Equal(plan.Moves.Count + plan.Trashed.Count, plan.Operation.FileCount);
        Assert.All(plan.Trashed, path => Assert.True(
            before.Single(i => Mods(i.RelativePath) == path) is { Kind: FileKind.Junk, Locked: false } junk
                && options.RemoveUnneeded && options.Locks.FolderHolding(junk.RelativePath) is null
                && !before.Any(s => s.Kind == FileKind.Script && Path.GetDirectoryName(s.RelativePath) == Path.GetDirectoryName(junk.RelativePath)),
            $"seed {seed}: {path} shouldn't be trashed"));
        Assert.All(plan.Moves, m => Assert.True(MayMove(m.Item, options), $"seed {seed}: {m.From} shouldn't move"));
        Assert.DoesNotContain(plan.Operation.Steps, s => s.Action == StepAction.DeleteDirectoryIfEmpty
            && options.Locks.FolderLocking(s.Source[("Mods".Length + 1)..]) is not null);
        Assert.Equal(plan.Moves.Count, plan.Moves.Select(m => m.To).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(plan.Operation.Steps, world.Plan(options).Operation.Steps); // deterministic

        world.Apply(plan);
        var trayMoves = plan.Moves.Count(m => m.Reason == MoveReason.Tray);
        Assert.Equal(before.Count - trayMoves - plan.Trashed.Count, world.Items.Count); // nothing lost: only tray files (and unneeded ones, to the trash) leave
        Assert.All(world.Items.Where(i => i.Kind == FileKind.Script && MayMove(i, options) && !HeldByItsPackage(world.Items, i, options)),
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
            return world.Plan(RandomOptions(random) with { RemoveUnneeded = seed % 2 == 0 });
        }).ToList();

        Assert.Contains(plans, p => p.RenamedCount > 0);
        Assert.Contains(plans, p => p.Moves.Any(m => m.Reason == MoveReason.KeptWithScript && m.Renamed));
        Assert.Contains(plans, p => p.Moves.Any(m => m.Reason == MoveReason.Tray));
        Assert.Contains(plans, p => p.Moves.Any(m => m.Reason == MoveReason.ScriptFolder && m.From.Count(c => c == '\\') > 2));
        Assert.Contains(plans, p => p.Operation.Steps.Any(s => s.Action == StepAction.DeleteDirectoryIfEmpty));
        Assert.Contains(plans, p => p.Moves.Any(m => m.To.Count(c => c == '\\') == 5)); // the deepest the cfg allows
        Assert.Contains(plans, p => p.Trashed.Count > 0); // "Remove unneeded files"
    }

    private static bool MayMove(OrganizeItem item, OrganizeOptions options) =>
        !item.Locked && options.Locks.FolderHolding(item.RelativePath) is null
        && (item.Problems & (FileProblems.Corrupt | FileProblems.Unreadable | FileProblems.EmptyFile)) == 0
        && item.Classification.Category != Category.Corrupt
        && item.Kind switch
        {
            FileKind.Package or FileKind.Script => true,
            FileKind.TrayItem => options.MoveTrayFiles,
            _ => false,
        };

    /// <summary>A script stays, however deep, when its same-named package can't move (it's locked): the pair never splits.</summary>
    private static bool HeldByItsPackage(IReadOnlyList<OrganizeItem> items, OrganizeItem script, OrganizeOptions options) =>
        items.Any(i => i.Kind == FileKind.Package && !MayMove(i, options)
            && string.Equals(i.RelativePath, Path.ChangeExtension(script.RelativePath, ".package"), StringComparison.OrdinalIgnoreCase));

    private static int Depth(OrganizeItem item) => item.RelativePath.Count(c => c == Path.DirectorySeparatorChar);

    private static OrganizeOptions RandomOptions(Random random)
    {
        FolderTemplate[] templates =
        [
            .. FolderTemplate.BuiltIn,
            FolderTemplate.Parse("CC/{Creator} Stuff/{Category}/{Subcategory}"),
            FolderTemplate.Parse("{Subcategory}"),
            FolderTemplate.Parse("{Creator} - {Cat}_{Subcategory}"),
            FolderTemplate.Parse("Mods/"),
        ];
        return new OrganizeOptions(
            templates[random.Next(templates.Length)],
            MaxPackageDepth: random.Next(0, 6),
            UnknownCreatorFolder: random.Next(2) == 0,
            MoveTrayFiles: random.Next(2) == 0);
    }

    /// <summary>
    /// Half the libraries get locks: a few files on their own (marked on the items, as the app does) and maybe a
    /// folder (only in the options, so the planner must find its files itself). Changes <paramref name="library"/>.
    /// </summary>
    private static LockSet RandomLocks(Random random, List<OrganizeItem> library)
    {
        if (random.Next(2) == 0)
        {
            return LockSet.Empty;
        }

        for (var i = 0; i < library.Count; i++)
        {
            if (random.Next(6) == 0)
            {
                library[i] = library[i] with { Locked = true };
            }
        }

        return new LockSet(random.Next(2) == 0 ? [Folders[random.Next(Folders.Length)]] : [], []);
    }


    [Theory]
    [MemberData(nameof(Seeds))]
    public void ValidNames_NeverPutTwoCategoriesIntoOneFolder(int seed)
    {
        var names = RandomNames(new Random(seed * 31));
        var categories = CategoryCatalog.Renamable.Where(k => !k.IsSubcategory).Select(k => k.Category).ToList();
        var subs = CategoryCatalog.Renamable.Where(k => k.IsSubcategory).Select(k => names.FolderOf(k.Subcategory ?? CasSubcategory.Other)).ToList();

        Assert.Equal(subs.Count, subs.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var folderOf in new Func<Category, string>[] { names.FolderOf, names.ShortFolderOf })
        {
            // The top level of {Category}/… and {Cat}/…, and the flat {Cat}_{Subcategory} / {Category}_{Subcategory}.
            var top = categories.Where(c => c != Category.CreateASim).Select(folderOf)
                .Concat(subs.Select(sub => $"{folderOf(Category.CreateASim)}_{sub}")).ToList();
            Assert.True(top.Count == top.Distinct(StringComparer.OrdinalIgnoreCase).Count(), $"seed {seed}: {string.Join(", ", top)}");
            Assert.Equal(categories.Count, categories.Select(folderOf).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    private static readonly string[] CategoryNames = ["CAS", "Stuff", "Build/Buy", "con", "Hair & Hats", "Ünïcode", "  spaced  ", "Tops", "CC", "Other", "Sims_Tops", "Create-a-Sim_Hair"];
    private static readonly string[] ShortNames = ["C", "BB2", "x", "Sims", "CAS_Hair", "Other"];
    private static readonly string[] OwnFolders = ["CC", @"CC\Hair", "CC Hair", @"a\b\c\d\e\f", "Build-Buy", "_Unknown Creator", @"my hair collection\new"];

    /// <summary>Half the libraries get renamed categories: random names, kept only while they're all valid (as the app saves them).</summary>
    private static CategoryCatalog RandomNames(Random random)
    {
        var catalog = CategoryCatalog.Default;
        if (random.Next(2) == 0)
        {
            return catalog;
        }

        foreach (var key in CategoryCatalog.Renamable)
        {
            if (random.Next(4) == 0)
            {
                var renamed = catalog.With(new CategoryEntry(key, CategoryNames[random.Next(CategoryNames.Length)],
                    random.Next(3) == 0 ? ShortNames[random.Next(ShortNames.Length)] : null,
                    random.Next(3) == 0 ? OwnFolders[random.Next(OwnFolders.Length)] : null));
                catalog = renamed.IsValid ? renamed : catalog;
            }
        }

        // A few categories of the user's own (Feature D): on their own, or under a built-in or an own category.
        var customs = random.Next(4);
        for (var id = 1; id <= customs; id++)
        {
            List<CategoryKey> parents = [.. catalog.Keys.Where(k => !catalog.IsSubcategory(k))];
            var parent = random.Next(2) == 0 ? (CategoryKey?)null : parents[random.Next(parents.Count)];
            var added = catalog.With(new CategoryEntry(CategoryKey.Custom(id), CategoryNames[random.Next(CategoryNames.Length)],
                Folder: random.Next(3) == 0 ? OwnFolders[random.Next(OwnFolders.Length)] : null, Parent: parent));
            catalog = added.IsValid ? added : catalog;
        }

        return catalog;
    }
    // Some files put in another category: one of the user's, a built-in one, or one that was deleted since.
    private static List<OrganizeItem> Assign(Random random, List<OrganizeItem> items, CategoryCatalog catalog)
    {
        List<CategoryKey> targets = [.. catalog.Keys, CategoryKey.Custom(99)];
        return [.. items.Select(i => random.Next(4) == 0 ? i with { Assigned = targets[random.Next(targets.Count)] } : i)];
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
