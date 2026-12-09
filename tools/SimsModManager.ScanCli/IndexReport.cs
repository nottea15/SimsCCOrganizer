using SimsModManager.Core;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Data;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;

namespace SimsModManager.ScanCli;

/// <summary>Report for an incremental scan: everything comes from index queries, not just the files inspected this time.</summary>
internal static class IndexReport
{
    private const int ListLimit = 10;

    public static async Task PrintAsync(TextWriter o, IndexResult r, FileRepository files, bool showAll, CancellationToken ct)
    {
        var limit = showAll ? int.MaxValue : ListLimit;
        var libraryId = r.Library.Id;

        o.WriteLine($"{ProductInfo.Name}: indexed {r.Scan.Paths.Mods}");
        o.WriteLine($"{Fmt.N(r.Inspected)} inspected · {Fmt.N(r.Unchanged)} unchanged · {Fmt.N(r.Removed)} removed"
            + $"{(r.FullRescan ? " · full rescan" : "")} · {r.Elapsed.TotalSeconds.ToString("0.00", Fmt.Culture)} s");
        o.WriteLine();

        var counts = await files.GetCategoryCountsAsync(libraryId, ct);
        o.WriteLine($"BY CATEGORY ({Fmt.N(counts.Sum(c => c.Files))} files · {Fmt.Size(counts.Sum(c => c.SizeBytes))})");
        foreach (var group in counts.GroupBy(c => c.Category).OrderByDescending(g => g.Sum(c => c.Files)))
        {
            o.WriteLine($"  {group.Key,-22}{Fmt.N(group.Sum(c => c.Files)),8}   {Fmt.Size(group.Sum(c => c.SizeBytes)),9}");
            if (group.Key == Category.CreateASim)
            {
                foreach (var sub in group.OrderByDescending(c => c.Files))
                {
                    o.WriteLine($"      {sub.CasSubcategory ?? CasSubcategory.Other,-18}{Fmt.N(sub.Files),8}");
                }
            }
        }

        o.WriteLine();
        var problems = await files.QueryAsync(libraryId, new FileQuery { AnyProblem = (FileProblems)~0, Limit = 100_000 }, ct);
        o.WriteLine($"PROBLEMS: {Fmt.N(problems.Count)} files");
        foreach (var f in problems.Take(limit))
        {
            o.WriteLine($"  {f.Problems,-28} {f.RelativePath}");
        }

        o.WriteLine();
        var duplicates = await files.GetDuplicatesAsync(libraryId, ct);
        o.WriteLine($"DUPLICATES: {Fmt.N(duplicates.Count)} groups · {Fmt.Size(duplicates.Sum(d => d.SizeBytes * (d.Files.Count - 1)))} wasted");
        foreach (var d in duplicates.Take(limit))
        {
            o.WriteLine($"  {string.Join("  =  ", d.Files.Select(f => f.RelativePath))}");
        }

        o.WriteLine();
        var conflicts = await files.GetConflictsAsync(libraryId, ct);
        o.WriteLine($"CONFLICTS: {Fmt.N(conflicts.Count)} resources overridden by more than one package");
        foreach (var group in conflicts
            .GroupBy(c => string.Join(" ↔ ", c.Files.Select(f => f.RelativePath)))
            .OrderByDescending(g => g.Count())
            .Take(limit))
        {
            o.WriteLine($"  {group.Key}");
            o.WriteLine($"      {Fmt.N(group.Count())} shared: {string.Join(", ", group.Select(c => ResourceTypes.NameOf(c.Key.Type)).Distinct())}");
        }
    }
}
