using System.Text.RegularExpressions;
namespace SimsModManager.Core.Creators;

/// <summary>
/// Turns per-file detections into what the creator review screen shows. Pure: indexes in the results point into
/// the input list, so the screen maps rows back to its own items.
/// </summary>
public static partial class CreatorReview
{
    public const int SampleCount = 2;
    public const int MaxSites = 3;

    /// <summary>The "Folder" chip next to download sites, for creators found by folder names.</summary>
    public const string FolderSite = "Folder";

    public static CreatorReviewResult Summarize(IReadOnlyList<ReviewFile> files, IReadOnlyCollection<string> confirmed)
    {
        ArgumentNullException.ThrowIfNull(files);
        var confirmedKeys = confirmed.Select(CreatorNames.KeyOf).ToHashSet(StringComparer.Ordinal);

        var creators = Enumerable.Range(0, files.Count)
            .Where(i => files[i].Match is { IsConfident: true })
            .GroupBy(i => files[i].Match!.Key, StringComparer.Ordinal) // Where above: Match is non-null
            .Select(g => Summarize(files, [.. g], confirmedKeys))
            .OrderByDescending(c => c.Files.Count).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        creators = MarkPossibleDuplicates(creators);

        var unknown = Enumerable.Range(0, files.Count).Where(i => files[i].Match is not { IsConfident: true }).ToList();
        var (clusters, loose) = Cluster(files, unknown);
        return new CreatorReviewResult(creators, clusters, loose, unknown.Count);
    }

    private static CreatorSummary Summarize(IReadOnlyList<ReviewFile> files, List<int> members, HashSet<string> confirmedKeys)
    {
        var matches = members.Select(i => files[i].Match).OfType<CreatorMatch>().ToList();
        var key = matches[0].Key;
        var name = matches.GroupBy(m => m.Name, StringComparer.Ordinal).MaxBy(g => g.Count())?.Key ?? matches[0].Name;

        var sites = members
            .Select(i => DownloadSource.From(files[i].Zone)?.Site)
            .OfType<string>()
            .GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key)
            .Take(MaxSites).ToList();
        if (sites.Count < MaxSites && matches.Any(m => m.Evidence.Any(e => e.Signal == CreatorSignal.Folder)))
        {
            sites.Add(FolderSite);
        }

        var (signal, basis) = Basis(matches);
        var samples = members
            .Select(i => FileName(files[i].RelativePath))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Take(SampleCount)
            .Select(f => Sample(f, matches.Select(m => m.Name).Distinct().Prepend(name)))
            .ToList();

        return new CreatorSummary(name, key, members, matches.Average(m => m.Confidence), sites, signal, basis, samples,
            confirmedKeys.Contains(key), PossibleDuplicateOf: null);
    }

    /// <summary>The clue most of the creator's files share, worded for the line under its name.</summary>
    private static (CreatorSignal Signal, string Text) Basis(List<CreatorMatch> matches)
    {
        var all = matches.SelectMany(m => m.Evidence.DistinctBy(e => e.Signal)).ToList();
        var signal = all
            .GroupBy(e => NameSignal(e.Signal))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key) // ties: the stronger kind of clue (enum order)
            .First().Key;
        var details = all.Where(e => NameSignal(e.Signal) == signal)
            .GroupBy(e => e.Detail, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count())
            .Select(g => g.First().Detail).ToList();

        var text = signal switch
        {
            CreatorSignal.UserRule => $"your rule: {details[0]}",
            CreatorSignal.Assigned => "files you moved here",
            CreatorSignal.SourceUrl => details[0],
            CreatorSignal.FileNamePrefix => "prefix " + string.Join(", ", details.Take(2)),
            CreatorSignal.KnownCreator => "a confirmed creator",
            CreatorSignal.SharedName => "shared file names",
            CreatorSignal.Folder => $"folder “{details[0]}”",
            CreatorSignal.ArchiveName => $"zip “{details[0]}”",
            CreatorSignal.SameArchive => "zip sibling group",
            _ => details[0],
        };
        return (signal, text);
    }

    /// <summary>All the ways of writing a name in a file name count as one kind of clue for the basis line.</summary>
    private static CreatorSignal NameSignal(CreatorSignal signal) => signal switch
    {
        CreatorSignal.BracketTag or CreatorSignal.ByLine or CreatorSignal.GluedName => CreatorSignal.FileNamePrefix,
        _ => signal,
    };

    private static CreatorSample Sample(string fileName, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var at = fileName.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                // Bold the separator after a leading name too, as the mockup does ("simsTrouble_").
                var end = at + name.Length;
                if (at <= 1 && end < fileName.Length && fileName[end] is '_' or '-' or ']' or ')')
                {
                    end++;
                }

                return new CreatorSample(fileName[..at], fileName[at..end], fileName[end..]);
            }
        }

        return new CreatorSample("", "", fileName);
    }

    /// <summary>
    /// "velvetcc" next to "Velvet CC": same letters and digits once spaces and punctuation go. The smaller row is
    /// flagged as a possible duplicate of the bigger one (Merge → Velvet CC).
    /// </summary>
    private static List<CreatorSummary> MarkPossibleDuplicates(List<CreatorSummary> creators)
    {
        var biggest = new Dictionary<string, CreatorSummary>(StringComparer.Ordinal);
        foreach (var c in creators) // most files first, so the first of each compact name is the biggest
        {
            biggest.TryAdd(Compact(c.Key), c);
        }

        return [.. creators.Select(c => biggest[Compact(c.Key)] is var top && !ReferenceEquals(top, c) ? c with { PossibleDuplicateOf = top.Name } : c)];
    }

    private static string Compact(string key) => string.Concat(key.Where(char.IsLetterOrDigit));

    private static (List<UnknownCluster> Clusters, List<int> Loose) Cluster(IReadOnlyList<ReviewFile> files, List<int> unknown)
    {
        var clusters = new List<UnknownCluster>();
        var claimed = new HashSet<int>();

        // 1. A short shared prefix ("PC-", "LC -", "[ab]"): too short to be a name by itself, but a rule can claim it.
        var byPrefix = unknown
            .Select(i => (Index: i, Prefix: ShortPrefix(FileName(files[i].RelativePath))))
            .Where(x => x.Prefix is not null)
            .GroupBy(x => x.Prefix!.Value.Key, StringComparer.Ordinal); // Where above: Prefix is non-null
        foreach (var group in byPrefix.Where(g => g.Count() >= CreatorDetector.SharedNameMinFiles).OrderByDescending(g => g.Count()))
        {
            var members = group.Select(x => x.Index).ToList();
            var written = group.GroupBy(x => x.Prefix!.Value.Text, StringComparer.Ordinal).MaxBy(g => g.Count())!.Key; // non-empty group
            var label = written.StartsWith('[') ? written + " *" : written + "*";
            clusters.Add(Make(files, members, label, CreatorRuleKind.Prefix, written));
            claimed.UnionWith(members);
        }

        // 2. A shared suggestion (a folder, a zip, a zip's majority) among the rest.
        var bySuggestion = unknown
            .Where(i => !claimed.Contains(i) && files[i].Match is not null)
            .GroupBy(i => files[i].Match!.Key, StringComparer.Ordinal); // Where above: Match is non-null
        foreach (var group in bySuggestion.Where(g => g.Count() >= 2).OrderByDescending(g => g.Count()))
        {
            var members = group.ToList();
            var first = files[members[0]].Match!; // grouped by it
            var folder = first.Evidence.FirstOrDefault(e => e.Signal == CreatorSignal.Folder)?.Detail;
            var label = folder is not null ? $"folder “{folder}”" : first.Name;
            clusters.Add(Make(files, members, label, folder is null ? null : CreatorRuleKind.Folder, folder));
            claimed.UnionWith(members);
        }

        var loose = unknown.Where(i => !claimed.Contains(i)).OrderBy(i => FileName(files[i].RelativePath), StringComparer.OrdinalIgnoreCase).ToList();
        return (clusters, loose);
    }

    private static UnknownCluster Make(IReadOnlyList<ReviewFile> files, List<int> members, string label, CreatorRuleKind? kind, string? pattern)
    {
        var suggestions = members.Select(i => files[i].Match).OfType<CreatorMatch>().ToList();
        var top = suggestions.GroupBy(m => m.Key, StringComparer.Ordinal).MaxBy(g => g.Count());
        var kinds = members.Select(i => files[i].Classification)
            .GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(2).ToList();

        // A suggestion only when at least half the cluster points the same way.
        if (top is null || top.Count() * 2 < members.Count)
        {
            return new UnknownCluster(label, members, kind, pattern, null, 0, null, kinds);
        }

        var percent = (int)Math.Round(top.Average(m => m.Confidence) * 100, MidpointRounding.AwayFromZero);
        var signal = top.SelectMany(m => m.Evidence).GroupBy(e => e.Signal).MaxBy(g => g.Count())?.Key;
        return new UnknownCluster(label, members, kind, pattern, top.First().Name, percent, signal, kinds);
    }

    private readonly record struct Prefix(string Key, string Text);

    private static Prefix? ShortPrefix(string fileName)
    {
        if (BracketPrefix().Match(fileName) is { Success: true } bracket)
        {
            return new Prefix("[" + bracket.Groups["p"].Value.ToUpperInvariant() + "]", bracket.Value.Trim());
        }

        return SeparatedPrefix().Match(fileName) is { Success: true } m
            ? new Prefix(m.Groups["p"].Value.ToUpperInvariant(), m.Value)
            : null;
    }

    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    [GeneratedRegex(@"^\s*\[(?<p>[\p{L}\p{N}]{1,12})\]")]
    private static partial Regex BracketPrefix();

    /// <summary>"PC-", "LC -", "bs_": a short token and its separator, as written.</summary>
    [GeneratedRegex(@"^(?<p>[\p{L}\p{N}]{2,12})\s*[_-]")]
    private static partial Regex SeparatedPrefix();
}
