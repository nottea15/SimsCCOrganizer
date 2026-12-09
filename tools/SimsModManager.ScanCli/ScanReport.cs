using System.Globalization;
using SimsModManager.Core;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;

namespace SimsModManager.ScanCli;

internal static class Fmt
{
    public static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static string N(int value) => value.ToString("N0", Culture);

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", Culture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", Culture) + " MB",
        >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0", Culture) + " KB",
        _ => bytes.ToString(Culture) + " B",
    };
}

/// <summary>Formats a <see cref="ScanResult"/> as the plain-text report from DEVELOPMENT_PLAN Phase 2.</summary>
internal static class ScanReport
{
    private const int ListLimit = 10;

    public static void Print(TextWriter o, ScanResult r, bool showAll)
    {
        var files = r.Files;
        var limit = showAll ? int.MaxValue : ListLimit;

        o.WriteLine($"{ProductInfo.Name}: scan of {r.Paths.Mods}");
        o.WriteLine($"{Fmt.N(files.Count)} files · {Fmt.Size(files.Sum(f => f.SizeBytes))} · scanned in {r.Elapsed.TotalSeconds.ToString("0.0", Fmt.Culture)} s · package depth limit {r.MaxPackageDepth} (Resource.cfg)");
        o.WriteLine();

        o.WriteLine("BY CATEGORY");
        foreach (var group in files.GroupBy(f => f.Classification.Category).OrderByDescending(g => g.Count()))
        {
            o.WriteLine($"  {Label(group.Key),-22}{Fmt.N(group.Count()),8}   {Fmt.Size(group.Sum(f => f.SizeBytes)),9}");
            if (group.Key == Category.CreateASim)
            {
                foreach (var sub in group.GroupBy(f => f.Classification.CasSubcategory ?? CasSubcategory.Other).OrderByDescending(g => g.Count()))
                {
                    o.WriteLine($"      {sub.Key,-18}{Fmt.N(sub.Count()),8}");
                }
            }
        }

        var mixed = files.Count(f => f.Classification.Hints.HasFlag(ClassificationHints.Mixed));
        if (mixed > 0)
        {
            o.WriteLine($"  ({Fmt.N(mixed)} packages mix content types, e.g. CAS + gameplay tuning)");
        }

        o.WriteLine();
        o.WriteLine("PROBLEMS");
        var anyProblem = false;
        foreach (var (flag, title, hint) in ProblemTypes)
        {
            var hits = files.Where(f => f.Problems.HasFlag(flag)).ToList();
            if (hits.Count == 0)
            {
                continue;
            }

            anyProblem = true;
            o.WriteLine($"  {title} ({Fmt.N(hits.Count)}): {hint}");
            foreach (var f in hits.Take(limit))
            {
                o.WriteLine($"      {f.RelativePath}{(f.Error is null ? "" : $"   [{f.Error}]")}");
            }

            More(o, hits.Count, limit);
        }

        if (!anyProblem)
        {
            o.WriteLine("  None found.");
        }

        o.WriteLine();
        var wasted = r.Duplicates.Sum(d => d.SizeBytes * (d.Files.Count - 1));
        o.WriteLine($"DUPLICATES: {Fmt.N(r.Duplicates.Count)} groups of identical files · {Fmt.Size(wasted)} wasted");
        foreach (var d in r.Duplicates.Take(limit))
        {
            o.WriteLine($"  {Fmt.Size(d.SizeBytes)} × {d.Files.Count}");
            foreach (var f in d.Files)
            {
                o.WriteLine($"      {f.RelativePath}");
            }
        }

        More(o, r.Duplicates.Count, limit);

        o.WriteLine();
        var conflictFiles = r.Conflicts.SelectMany(c => c.Files).Select(f => f.RelativePath).Distinct().Count();
        o.WriteLine($"CONFLICTS: {Fmt.N(r.Conflicts.Count)} resources overridden by more than one package ({Fmt.N(conflictFiles)} packages involved)");
        foreach (var group in r.Conflicts
            .GroupBy(c => string.Join(" ↔ ", c.Files.Select(f => f.RelativePath).Order(StringComparer.OrdinalIgnoreCase)))
            .OrderByDescending(g => g.Count())
            .Take(limit))
        {
            var types = string.Join(", ", group.Select(c => ResourceTypes.NameOf(c.Key.Type)).Distinct());
            o.WriteLine($"  {group.Key}");
            o.WriteLine($"      {Fmt.N(group.Count())} shared resources: {types}");
        }

        if (!showAll)
        {
            o.WriteLine();
            o.WriteLine("(lists are truncated to 10 entries; pass --all for everything)");
        }
    }

    private static readonly (FileProblems Flag, string Title, string Hint)[] ProblemTypes =
    [
        (FileProblems.ScriptTooDeep, "Script mods too deep", ".ts4script files only load ≤1 folder below Mods"),
        (FileProblems.PackageTooDeep, "Packages too deep", "deeper than Resource.cfg allows, so the game won't load them"),
        (FileProblems.TrayFileInMods, "Tray files in Mods", "these belong in the Tray folder"),
        (FileProblems.UnextractedArchive, "Unextracted archives", "the game ignores .zip/.rar/.7z; extract them"),
        (FileProblems.Corrupt, "Corrupt or unreadable", "truncated downloads or not really Sims 4 files"),
        (FileProblems.EmptyFile, "Empty files", "0 bytes"),
        (FileProblems.Unreadable, "Couldn't open", "locked by another program or access denied; rescan later"),
    ];

    private static void More(TextWriter o, int total, int limit)
    {
        if (total > limit)
        {
            o.WriteLine($"      … and {Fmt.N(total - limit)} more");
        }
    }

    private static string Label(Category c) => c switch
    {
        Category.CreateASim => "Create-a-Sim",
        Category.BuildBuy => "Build/Buy",
        Category.ScriptMod => "Script mods",
        Category.Tuning => "Gameplay / tuning",
        Category.PoseAnimation => "Poses & animations",
        Category.TrayItem => "Tray files",
        Category.Archive => "Archives",
        Category.Config => "Config",
        Category.Junk => "Readmes & junk",
        Category.Corrupt => "Corrupt",
        _ => "Unknown",
    };
}
