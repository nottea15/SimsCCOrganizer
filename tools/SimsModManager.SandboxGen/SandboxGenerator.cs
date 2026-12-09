using SimsModManager.Core.Game;
using SimsModManager.TestKit;

namespace SimsModManager.SandboxGen;

/// <summary>
/// Creates a fake "The Sims 4" user folder with a realistically messy Mods tree built from synthetic
/// packages (DEVELOPMENT_PLAN Part A½, layer 2). All creator names are invented.
/// </summary>
internal static class SandboxGenerator
{
    public const string MarkerFileName = ".smm-sandbox";

    private static readonly string[] Creators = ["simsTrouble", "PixelPeach", "luxeAtelier", "MoonlitBuilds", "VelvetCC", "cozyBunnySims", "greenWillowCC"];

    private static readonly (string Domain, string UrlFormat)[] Sources =
    [
        ("patreon.com", "https://www.patreon.com/{0}"),
        ("thesimsresource.com", "https://www.thesimsresource.com/artists/{0}/"),
        ("tumblr.com", "https://{0}.tumblr.com/post/123456"),
        ("curseforge.com", "https://www.curseforge.com/sims4/create-a-sim/{0}"),
    ];

    private static readonly (string Name, int BodyType)[] CasItems =
    [
        ("WavyBob_Hair", 2), ("Ribbon_Ponytail", 2), ("Chignon_Paris", 2), ("Cargo_Pants", 7), ("Crop_Top", 6),
        ("Satin_Gown", 5), ("Heels_01", 8), ("Pearl_Earrings", 10), ("Glossy_Lips", 29), ("Freckles_Set", 39),
        ("Sun_Hat", 1), ("Rose_Tattoo", 47), ("Bold_Brows", 34), ("Doe_Eyes", 35),
    ];

    private static readonly string[] BuildBuyItems = ["Rattan_Chair", "Kitchen_Set_v2", "Boho_Rug", "Plant_Pothos", "Terrarium", "Vintage_Lamp", "Velvet_Sofa"];

    public static async Task<string> CreateAsync(string targetDirectory, int bulkFiles, CancellationToken ct = default)
    {
        var root = Path.Combine(Path.GetFullPath(targetDirectory), "The Sims 4");

        // The marker below authorizes a later recursive delete, so it may only ever go into a folder we create.
        if (Directory.Exists(root))
        {
            throw new IOException($"'{root}' already exists; SandboxGen only creates new folders.");
        }

        var paths = new GamePaths(root);
        Directory.CreateDirectory(paths.Mods);
        Directory.CreateDirectory(paths.Tray);
        await File.WriteAllTextAsync(Path.Combine(root, MarkerFileName), "Created by SimsModManager SandboxGen. Safe to delete.", ct);
        await File.WriteAllTextAsync(paths.GameVersionFile, "1.112.519.1020", ct);
        await File.WriteAllTextAsync(paths.ResourceCfg,
            "Priority 500\nPackedFile *.package\nPackedFile */*.package\nPackedFile */*/*.package\n" +
            "PackedFile */*/*/*.package\nPackedFile */*/*/*/*.package\nPackedFile */*/*/*/*/*.package\n", ct);

        var mods = paths.Mods;
        var random = new Random(4);

        // --- Hand-placed "story" files: one of every situation the app must handle -------------------
        await Cas(mods, @"new stuff dec\simsTrouble_WavyBob_Hair.package", 2, "simsTrouble", 0, ct);
        await Cas(mods, @"new stuff dec\[PixelPeach] Ribbon Ponytail.package", 2, "PixelPeach", 2, ct);
        await Cas(mods, @"new stuff dec\VelvetCC_satin_gown.package", 5, "VelvetCC", 0, ct);
        await Cas(mods, @"new stuff dec\velvet_heels_01.package", 8, "VelvetCC", 0, ct);
        await Cas(mods, @"hair stuff\luxe_chignon_paris.package", 2, "luxeAtelier", 1, ct);
        await Cas(mods, @"hair stuff\xyz_curly_afro_v3.package", 2, creator: null, source: -1, ct);
        await Cas(mods, @"untitled(3).package", 8, creator: null, source: -1, ct);
        await Cas(mods, @"newhair_final_FINAL.package", 2, creator: null, source: -1, ct);
        await Object(mods, @"moonlitbuilds stuff\mb_rattan_chair.package", "MoonlitBuilds", 0, ct);
        await Object(mods, @"moonlitbuilds stuff\moonlit_kitchen_set_v2.package", "MoonlitBuilds", 0, ct);

        // Script mod: the .ts4script is 2 folders deep (won't load) and separated from its .package.
        ScriptBuilder.Save(Path.Combine(mods, "SCRIPTS!!", "old", "pp_hairphysics.ts4script"), "pp_hairphysics");
        await new PackageBuilder().AddTuning(creatorPrefix: "PixelPeach").SaveAsync(Path.Combine(mods, "SCRIPTS!!", "pp_hairphysics.package"), ct);
        ScriptBuilder.Save(Path.Combine(mods, "cozyBunnySims", "cozybunny_BetterBakery.ts4script"), "cozybunny_betterbakery");
        await new PackageBuilder().AddTuning(creatorPrefix: "cozyBunnySims").SaveAsync(Path.Combine(mods, "cozyBunnySims", "cozybunny_BetterBakery.package"), ct);

        // Gameplay tuning, poses.
        await new PackageBuilder().AddTuning(creatorPrefix: "greenWillowCC").AddTuning().SaveAsync(Path.Combine(mods, "Gameplay", "gw_more_traits.package"), ct);
        await new PackageBuilder().AddClip().AddClip().AddClip().AddStringTable().SaveAsync(Path.Combine(mods, "Poses", "luxe_couple_poses.package"), ct);

        // Problems.
        await Cas(mods, @"a\b\c\d\e\f\way_too_deep_top.package", 6, "simsTrouble", 0, ct);   // depth 6 > 5
        await File.WriteAllTextAsync(Path.Combine(mods, "0x00000000!0x8a2f4b.householdbinary"), "tray data", ct);
        await File.WriteAllTextAsync(Path.Combine(mods, "0x00000002!0x8a2f4b.trayitem"), "tray data", ct);
        await File.WriteAllBytesAsync(Path.Combine(mods, "half_downloaded_dress.package"), "DBPF"u8.ToArray(), ct);   // corrupt
        await File.WriteAllBytesAsync(Path.Combine(mods, "empty.package"), [], ct);
        await File.WriteAllTextAsync(Path.Combine(mods, "new stuff dec", "Terms of use.txt"), "Do not reupload.", ct);
        await File.WriteAllTextAsync(Path.Combine(mods, "new stuff dec", "Download here.url"), "[InternetShortcut]\nURL=https://example.com", ct);

        // An unextracted archive (a real zip that contains a package).
        var zipPath = Path.Combine(mods, "Downloads", "greenWillow_plant_pack.zip");
        Directory.CreateDirectory(Path.Combine(mods, "Downloads"));
        var inner = Path.Combine(Path.GetTempPath(), $"smm-inner-{Guid.NewGuid():N}.package");
        await new PackageBuilder().AddObject().SaveAsync(inner, ct);
        using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, inner, "gw_plant_pothos.package");
        }

        File.Delete(inner);

        // Exact duplicates (same file downloaded twice).
        CopyDuplicate(mods, @"new stuff dec\simsTrouble_WavyBob_Hair.package", @"hair stuff\simsTrouble_WavyBob_Hair (1).package");
        CopyDuplicate(mods, @"moonlitbuilds stuff\mb_rattan_chair.package", @"mb_rattan_chair.package");

        // A resource conflict: two different "default replacement" sofas overriding the same object.
        var shared = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(shared).SaveAsync(Path.Combine(mods, "Defaults", "luxe_sofa_default.package"), ct);
        await new PackageBuilder().AddObject(shared).AddStringTable().SaveAsync(Path.Combine(mods, "velvet_sofa_default.package"), ct);

        // --- Bulk files, so scrolling/performance can be tested -----------------------------------------
        for (var i = 0; i < bulkFiles; i++)
        {
            ct.ThrowIfCancellationRequested();
            var creator = Creators[random.Next(Creators.Length)];
            var folder = random.Next(4) switch { 0 => "", 1 => creator, 2 => "new stuff", _ => $@"CC\{creator}" };
            if (random.Next(3) == 0)
            {
                var item = BuildBuyItems[random.Next(BuildBuyItems.Length)];
                await Object(mods, Path.Combine(folder, $"{creator}_{item}_{i:D4}.package"), creator, random.Next(Sources.Length), ct);
            }
            else
            {
                var (name, bodyType) = CasItems[random.Next(CasItems.Length)];
                await Cas(mods, Path.Combine(folder, $"{creator}_{name}_{i:D4}.package"), bodyType, creator, random.Next(Sources.Length), ct);
            }
        }

        CopyPrivateFixtures(mods);
        return root;
    }

    /// <summary>
    /// Copies real CC samples from the git-ignored tests/fixtures/private/ (if present) into Mods\Real CC\,
    /// so the sandbox can mix synthetic and real files. Only copies; the samples themselves are never touched.
    /// </summary>
    private static void CopyPrivateFixtures(string mods)
    {
        var source = FindPrivateFixtures();
        if (source is null)
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(mods, "Real CC", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? mods);
            File.Copy(file, target);
        }
    }

    /// <summary>Walks up from the tool's build output to the repo root (the folder with SimsModManager.slnx).</summary>
    private static string? FindPrivateFixtures()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SimsModManager.slnx")))
            {
                var fixtures = Path.Combine(dir.FullName, "tests", "fixtures", "private");
                return Directory.Exists(fixtures) ? fixtures : null;
            }
        }

        return null;
    }

    /// <summary>Deletes a sandbox, but only one that SandboxGen created (it carries the marker file).</summary>
    public static bool TryDelete(string targetDirectory)
    {
        var root = Path.Combine(Path.GetFullPath(targetDirectory), "The Sims 4");
        if (!File.Exists(Path.Combine(root, MarkerFileName)))
        {
            return false;
        }

        Directory.Delete(root, recursive: true);
        return true;
    }

    private static async Task Cas(string mods, string relative, int bodyType, string? creator, int source, CancellationToken ct)
    {
        var path = Path.Combine(mods, relative);
        var builder = new PackageBuilder();
        for (var swatch = 0; swatch < 3; swatch++)
        {
            builder.AddCasPart(bodyType);
        }

        await builder.AddStringTable().SaveAsync(path, ct);
        MarkDownloaded(path, creator, source);
    }

    private static async Task Object(string mods, string relative, string? creator, int source, CancellationToken ct)
    {
        var path = Path.Combine(mods, relative);
        await new PackageBuilder().AddObject().AddStringTable().SaveAsync(path, ct);
        MarkDownloaded(path, creator, source);
    }

    private static void CopyDuplicate(string mods, string from, string to)
    {
        var target = Path.Combine(mods, to);
        Directory.CreateDirectory(Path.GetDirectoryName(target) ?? mods);
        File.Copy(Path.Combine(mods, from), target);
    }

    /// <summary>
    /// Adds the Zone.Identifier stream browsers attach to downloads ("Mark of the Web"), which is what the
    /// creator detector reads to find the source site. Silently skipped on file systems without streams.
    /// </summary>
    private static void MarkDownloaded(string path, string? creator, int source)
    {
        if (creator is null || source < 0)
        {
            return;
        }

        var url = string.Format(System.Globalization.CultureInfo.InvariantCulture, Sources[source].UrlFormat, creator.ToLowerInvariant());
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl={url}\r\nHostUrl={url}download\r\n");
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            // FAT32/exFAT drives have no alternate data streams; the sandbox still works without them.
        }
    }
}
