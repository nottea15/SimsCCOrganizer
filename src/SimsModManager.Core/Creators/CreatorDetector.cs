using System.Text.RegularExpressions;

namespace SimsModManager.Core.Creators;

/// <summary>
/// Decides who made each file by scoring clues (<see cref="CreatorSignal"/>) and combining the ones that agree.
/// Pure and in memory: it runs over the whole library each time it loads (a library-wide pass is needed anyway, for
/// shared names and same-archive groups), and only the user's decisions (<see cref="CreatorRuleSet"/>) are stored.
/// </summary>
/// <remarks>
/// Agreeing clues combine like independent chances of being right: 1 − (1 − a)(1 − b)… A file-name prefix (0.6)
/// and a folder of the same name (0.45) give 0.78; a prefix alone gives 0.6. Clues for different names compete,
/// and the best total wins. A user rule always wins, at 100%. Below <see cref="Threshold"/> the best guess is kept
/// as a suggestion, but the file counts as "Unknown creator". Scores are deliberately round numbers: they are
/// tuned by tests with real-world-looking names, not derived.
/// </remarks>
public static class CreatorDetector
{
    /// <summary>Confidence from which a guess is trusted (the review screen's "Below 50% → Unknown creator").</summary>
    public const double Threshold = 0.5;

    internal const double UrlScore = 0.85;
    internal const double BracketScore = 0.75;
    internal const double KnownNameScore = 0.7;
    internal const double PrefixScore = 0.6;
    internal const double ByLineScore = 0.7;
    internal const double GluedNameScore = 0.3;    // only when shared: with SharedName, 0.51
    internal const double FolderScore = 0.45;      // alone, only a suggestion: folders are often topics or batches
    internal const double ArchiveNameScore = 0.45;
    internal const double SameArchiveScore = 0.45;
    internal const double SharedNameScore = 0.3;
    internal const double KnownCreatorBoost = 0.5;
    internal const double ShortPrefixScore = 0.3;  // "LC - …", only when shared
    internal const double ShortNameMax = 0.45;     // initials stay a suggestion until the user confirms them
    internal const double MaxDetected = 0.99;      // 100% is reserved for the user's own rules

    /// <summary>A file-name name shared by this many files is more likely a creator than a word.</summary>
    public const int SharedNameMinFiles = 3;

    /// <summary>
    /// A creator spreads to unattributed files of one zip only when it clearly dominates the zip's attributed files.
    /// A zip of a whole Mods folder (common when moving between PCs) has no such creator, so nothing spreads.
    /// </summary>
    internal const double SameArchiveDominance = 0.8;
    internal const int SameArchiveMinFiles = 2;

    /// <summary>Known names shorter than this aren't looked for inside words ("Ali" in "Alicehair").</summary>
    internal const int KnownNameMinLength = 5;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);

    private readonly record struct Candidate(string Name, double Score, CreatorEvidence Evidence);

    public static IReadOnlyList<CreatorMatch?> Detect(IReadOnlyList<CreatorInput> files, CreatorRuleSet? rules = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        var knowledge = Knowledge.From(rules ?? CreatorRuleSet.Empty);
        var sources = files.Select(f => DownloadSource.From(f.Zone)).ToArray();
        var results = new CreatorMatch?[files.Count];
        var candidates = new List<Candidate>?[files.Count];
        var named = new int[files.Count]; // index + 1 of the file-name clue in the file's candidates; 0 = none
        var glued = new CreatorNames.Found?[files.Count];
        var gluedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var initials = new CreatorNames.Found?[files.Count];
        var initialsCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        // Pass 1: the clues each file carries by itself.
        for (var i = 0; i < files.Count; i++)
        {
            var path = files[i].RelativePath;
            var fileName = FileName(path);
            if (knowledge.IsUnattributed(fileName))
            {
                continue; // no candidates either, so no later pass (zip siblings) gives it a creator
            }

            if (knowledge.MatchRule(path, fileName, files[i].Zone) is { } ruled)
            {
                results[i] = ruled;
                continue;
            }

            var list = new List<Candidate>(4);
            if (sources[i] is { Creator: { } urlName, CreatorUrl: { } url })
            {
                list.Add(new(urlName, UrlScore, new(CreatorSignal.SourceUrl, url)));
            }

            // A name marked "Not a creator" falls through to the weaker file-name clues and to the folder.
            if (CreatorNames.FromFileName(CreatorNames.FileNameWithoutExtension(path)) is { } found && !knowledge.IsIgnored(found.Name))
            {
                var score = found.Signal switch
                {
                    CreatorSignal.BracketTag => BracketScore,
                    CreatorSignal.ByLine => ByLineScore,
                    _ => PrefixScore,
                };
                list.Add(new(found.Name, score, new(found.Signal, found.Text)));
                named[i] = list.Count;
            }
            else if (knowledge.KnownNameAtStart(fileName) is { } known)
            {
                list.Add(new(known, KnownNameScore, new(CreatorSignal.KnownCreator, known)));
            }
            else if (CreatorNames.FromShortPrefix(fileName) is { } shortName && !knowledge.IsIgnored(shortName.Name))
            {
                initials[i] = shortName;
                var key = CreatorNames.KeyOf(knowledge.Canonical(shortName.Name));
                initialsCounts[key] = initialsCounts.GetValueOrDefault(key) + 1;
            }
            else if (CreatorNames.FromGluedName(fileName) is { } gluedName && !knowledge.IsIgnored(gluedName.Name))
            {
                glued[i] = gluedName;
                var key = CreatorNames.KeyOf(knowledge.Canonical(gluedName.Name));
                gluedCounts[key] = gluedCounts.GetValueOrDefault(key) + 1;
            }

            if (FolderCreator(path, knowledge) is { } folder)
            {
                list.Add(new(folder, FolderScore, new(CreatorSignal.Folder, folder)));
            }

            if (sources[i]?.ArchiveName is { } archive && ArchiveCreator(archive) is { } archiveCreator && !knowledge.IsIgnored(archiveCreator))
            {
                list.Add(new(archiveCreator, ArchiveNameScore, new(CreatorSignal.ArchiveName, archive)));
            }

            candidates[i] = list;
        }

        MergeStems(candidates, named);
        var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < files.Count; i++)
        {
            if (named[i] > 0 && candidates[i] is { } list)
            {
                var key = CreatorNames.KeyOf(knowledge.Canonical(list[named[i] - 1].Name));
                nameCounts[key] = nameCounts.GetValueOrDefault(key) + 1;
            }
        }

        var sharedNames = SharedNamesByLength(candidates, named, nameCounts, knowledge);

        // Pass 2: library-wide context (shared names, confirmed creators), then the best combination per file.
        for (var i = 0; i < files.Count; i++)
        {
            if (candidates[i] is not { } list)
            {
                continue;
            }

            // A name many files carry, glued to the start of one that has no separator: "ShakeProductions598".
            if (named[i] == 0 && list.All(c => c.Evidence.Signal != CreatorSignal.KnownCreator)
                && SharedNameAtStart(sharedNames, FileName(files[i].RelativePath)) is { } shared)
            {
                list.Add(new(shared, PrefixScore, new(CreatorSignal.GluedName, shared + "…")));
            }
            else if (initials[i] is { } s && initialsCounts.GetValueOrDefault(CreatorNames.KeyOf(knowledge.Canonical(s.Name))) >= SharedNameMinFiles)
            {
                list.Add(new(s.Name, ShortPrefixScore, new(s.Signal, s.Text)));
            }
            else if (glued[i] is { } g && gluedCounts.GetValueOrDefault(CreatorNames.KeyOf(knowledge.Canonical(g.Name))) is var gluedCount and >= SharedNameMinFiles)
            {
                list.Add(new(g.Name, GluedNameScore, new(CreatorSignal.GluedName, g.Text)));
                list.Add(new(g.Name, SharedNameScore, new(CreatorSignal.SharedName, $"{gluedCount} files")));
            }

            foreach (var c in list.ToList())
            {
                var key = CreatorNames.KeyOf(knowledge.Canonical(c.Name));
                if (c.Evidence.Signal is CreatorSignal.FileNamePrefix or CreatorSignal.BracketTag or CreatorSignal.ByLine
                    && nameCounts.GetValueOrDefault(key) is var count and >= SharedNameMinFiles)
                {
                    list.Add(new(c.Name, SharedNameScore, new(CreatorSignal.SharedName, $"{count} files")));
                }
            }

            foreach (var key in list.Select(c => CreatorNames.KeyOf(knowledge.Canonical(c.Name))).Distinct().ToList())
            {
                if (knowledge.Known.TryGetValue(key, out var display) && list.All(c => c.Evidence.Signal != CreatorSignal.KnownCreator))
                {
                    list.Add(new(display, KnownCreatorBoost, new(CreatorSignal.KnownCreator, display)));
                }
            }

            results[i] = Combine(list, knowledge);
        }

        // Pass 3: files a zip's dominant creator can vouch for.
        AddSameArchive(files, sources, candidates, results, knowledge);
        return results;
    }

    /// <summary>
    /// File-name names that differ only by an item number or category word glued to their end ("ShakeProductions969",
    /// "ShakeProductions992"; "GCSHat", "GCSAcc") become their shared stem. A stem needs at least two different
    /// names, so a name that merely ends in digits ("bbygyal123", "Darte77") stays whole.
    /// </summary>
    private static void MergeStems(List<Candidate>?[] candidates, int[] named)
    {
        var stems = new Dictionary<string, (string Stem, HashSet<string> Names)>(StringComparer.Ordinal);
        for (var i = 0; i < candidates.Length; i++)
        {
            if (named[i] > 0 && candidates[i] is { } list && list[named[i] - 1] is { Evidence.Signal: CreatorSignal.FileNamePrefix } c)
            {
                var stem = CreatorNames.StemOf(c.Name);
                var key = CreatorNames.KeyOf(stem ?? c.Name);
                if (!stems.TryGetValue(key, out var entry))
                {
                    entry = (stem ?? "", new HashSet<string>(StringComparer.Ordinal));
                    stems[key] = entry;
                }
                else if (entry.Stem.Length == 0 && stem is not null)
                {
                    stems[key] = entry = (stem, entry.Names);
                }

                entry.Names.Add(CreatorNames.KeyOf(c.Name));
            }
        }

        for (var i = 0; i < candidates.Length; i++)
        {
            if (named[i] > 0 && candidates[i] is { } list && list[named[i] - 1] is { Evidence.Signal: CreatorSignal.FileNamePrefix } c
                && stems.TryGetValue(CreatorNames.KeyOf(CreatorNames.StemOf(c.Name) ?? c.Name), out var entry)
                && entry is { Stem.Length: > 0, Names.Count: >= 2 })
            {
                list[named[i] - 1] = c with { Name = entry.Stem };
            }
        }
    }

    /// <summary>File-name names shared by enough files, and long enough, to be looked for inside other names. Longest first.</summary>
    private static List<string> SharedNamesByLength(
        List<Candidate>?[] candidates, int[] named, Dictionary<string, int> nameCounts, Knowledge knowledge)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < candidates.Length; i++)
        {
            if (named[i] > 0 && candidates[i] is { } list && knowledge.Canonical(list[named[i] - 1].Name) is var name
                && CreatorNames.KeyOf(name) is { Length: >= KnownNameMinLength } key
                && nameCounts.GetValueOrDefault(key) >= SharedNameMinFiles)
            {
                names.TryAdd(key, name);
            }
        }

        return [.. names.Values.OrderByDescending(n => n.Length)];
    }

    /// <summary>The longest shared name <paramref name="fileName"/> starts with, unless it runs on into a lower-case word.</summary>
    private static string? SharedNameAtStart(List<string> names, string fileName) =>
        names.FirstOrDefault(n => fileName.Length > n.Length && fileName.StartsWith(n, StringComparison.OrdinalIgnoreCase)
            && !char.IsLower(fileName[n.Length]));

    private static void AddSameArchive(IReadOnlyList<CreatorInput> files, DownloadSource?[] sources,
        List<Candidate>?[] candidates, CreatorMatch?[] results, Knowledge knowledge)
    {
        var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < files.Count; i++)
        {
            if (sources[i]?.ArchiveKey is { } archive)
            {
                (groups.TryGetValue(archive, out var members) ? members : groups[archive] = []).Add(i);
            }
        }

        foreach (var members in groups.Values)
        {
            var attributed = new List<CreatorMatch>();
            foreach (var i in members)
            {
                if (results[i] is { IsConfident: true } match)
                {
                    attributed.Add(match);
                }
            }

            var top = attributed.GroupBy(m => m.Key, StringComparer.Ordinal).MaxBy(g => g.Count());
            if (top is null || top.Count() < SameArchiveMinFiles || top.Count() < SameArchiveDominance * attributed.Count)
            {
                continue;
            }

            var name = top.First().Name;
            var detail = $"{top.Count()} of the files in {sources[members[0]]?.ArchiveName}";
            foreach (var i in members)
            {
                if (results[i] is not { IsConfident: true } && candidates[i] is { } list)
                {
                    list.Add(new(name, SameArchiveScore, new(CreatorSignal.SameArchive, detail)));
                    results[i] = Combine(list, knowledge);
                }
            }
        }
    }
    private static CreatorMatch? Combine(List<Candidate> all, Knowledge knowledge)
    {
        // "Not a creator" names drop out here, whichever clue brought them (a URL, a shared name, a stem, a zip).
        var list = all.Where(c => !knowledge.IsIgnored(c.Name)).ToList();
        if (list.Count == 0)
        {
            return null;
        }

        var best = list
            .GroupBy(c => CreatorNames.KeyOf(knowledge.Canonical(c.Name)), StringComparer.Ordinal)
            .Select(g => (Group: g, Score: Capped(g.Key, 1 - g.Aggregate(1.0, (miss, c) => miss * (1 - c.Score)), knowledge)))
            .MaxBy(x => x.Score); // ties: the first, i.e. the strongest clue's name (clues are added strongest first)

        var name = knowledge.Canonical(best.Group.MaxBy(c => c.Score).Name);
        var evidence = best.Group.Select(c => c.Evidence).Distinct().ToList();
        return new CreatorMatch(name, Math.Min(best.Score, MaxDetected), evidence);
    }

    /// <summary>Initials ("LC") could be anyone: below the threshold however many clues agree, unless confirmed.</summary>
    private static double Capped(string key, double score, Knowledge knowledge) =>
        CreatorNames.IsShortName(key) && !knowledge.Known.ContainsKey(key) ? Math.Min(score, ShortNameMax) : score;

    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>
    /// The nearest folder (walking up from the file) named after a creator. A folder marked "Not a creator" is
    /// skipped: with "Hair" ignored, "simsTrouble\Hair\bob.package" is simsTrouble's.
    /// </summary>
    private static string? FolderCreator(string path, Knowledge knowledge)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var j = segments.Length - 2; j >= 0; j--)
        {
            if (CreatorNames.FromFolderName(segments[j]) is { } name && !knowledge.IsIgnored(name))
            {
                return name;
            }
        }

        return null;
    }

    private static string? ArchiveCreator(string archiveName) =>
        CreatorNames.FromFileName(archiveName)?.Name ?? CreatorNames.FromFolderName(archiveName);

    /// <summary>The rule set, prepared for matching every file of a library.</summary>
    private sealed class Knowledge
    {
        private readonly List<(CreatorRule Rule, Regex? Regex)> _rules = [];
        private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
        private readonly List<(string Key, string Display)> _knownByLength = [];
        private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _ignored = new(StringComparer.Ordinal);
        private readonly HashSet<string> _unattributed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Confirmed creators by key → their display name.</summary>
        public Dictionary<string, string> Known { get; } = new(StringComparer.Ordinal);

        public static Knowledge From(CreatorRuleSet set)
        {
            var k = new Knowledge();
            foreach (var name in set.KnownCreators.Where(n => !string.IsNullOrWhiteSpace(n)))
            {
                k.Known.TryAdd(CreatorNames.KeyOf(name), name.Trim());
            }

            // OrderBy is stable: equal priorities keep the order they were given in (the repository's: newest first).
            foreach (var rule in set.Rules.OrderByDescending(r => r.Priority))
            {
                if (rule.Kind == CreatorRuleKind.FileName)
                {
                    // A dictionary, not the rule list: moving files one by one can leave thousands of these.
                    k._files.TryAdd(rule.Pattern.Trim(), rule.Creator.Trim());
                }
                else if (rule.Kind == CreatorRuleKind.Alias)
                {
                    k._aliases.TryAdd(CreatorNames.KeyOf(rule.Pattern), rule.Creator.Trim());
                }
                else if (rule.Kind != CreatorRuleKind.Regex)
                {
                    k._rules.Add((rule, null));
                }
                else if (TryCompile(rule.Pattern) is { } regex)
                {
                    k._rules.Add((rule, regex));
                }
            }

            k._unattributed.UnionWith(set.UnknownFiles.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()));
            k._ignored.UnionWith(set.NotCreators.Where(n => !string.IsNullOrWhiteSpace(n)).Select(CreatorNames.KeyOf));
            k._knownByLength.AddRange(k.Known
                .Where(p => p.Key.Length >= KnownNameMinLength)
                .OrderByDescending(p => p.Key.Length)
                .Select(p => (p.Key, p.Value)));
            return k;
        }

        /// <summary>The name an alias points to, the confirmed spelling of a known creator, or the name as it is.</summary>
        public string Canonical(string name)
        {
            var key = CreatorNames.KeyOf(name);
            return _aliases.TryGetValue(key, out var target) ? target : Known.GetValueOrDefault(key, name.Trim());
        }

        /// <summary>A file name the user moved to Unknown.</summary>
        public bool IsUnattributed(string fileName) => _unattributed.Count > 0 && _unattributed.Contains(fileName);

        /// <summary>A name the user marked "Not a creator", as written or through an alias.</summary>
        public bool IsIgnored(string name) =>
            _ignored.Count > 0 && (_ignored.Contains(CreatorNames.KeyOf(name)) || _ignored.Contains(CreatorNames.KeyOf(Canonical(name))));

        public string? KnownNameAtStart(string fileName) =>
            _knownByLength.FirstOrDefault(k => fileName.StartsWith(k.Key, StringComparison.OrdinalIgnoreCase)).Display;

        public CreatorMatch? MatchRule(string path, string fileName, Files.ZoneInfo? zone)
        {
            if (_files.TryGetValue(fileName, out var assigned))
            {
                return new CreatorMatch(Canonical(assigned), 1.0, [new(CreatorSignal.Assigned, "set by you")]);
            }

            foreach (var (rule, regex) in _rules)
            {
                if (Matches(rule, regex, path, fileName, zone))
                {
                    return new CreatorMatch(Canonical(rule.Creator), 1.0, [new(CreatorSignal.UserRule, Describe(rule))]);
                }
            }

            return null;
        }

        private static bool Matches(CreatorRule rule, Regex? regex, string path, string fileName, Files.ZoneInfo? zone)
        {
            switch (rule.Kind)
            {
                case CreatorRuleKind.Prefix:
                    return rule.Pattern.Length > 0 && fileName.StartsWith(rule.Pattern, StringComparison.OrdinalIgnoreCase);
                case CreatorRuleKind.Folder:
                    var folders = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)[..^1];
                    return folders.Any(f => f.Equals(rule.Pattern.Trim(), StringComparison.OrdinalIgnoreCase));
                case CreatorRuleKind.Domain:
                    var domain = rule.Pattern.Trim().ToLowerInvariant();
                    return domain.Length > 0 && new[] { zone?.HostUrl, zone?.ReferrerUrl }
                        .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && !uri.IsFile ? uri.IdnHost.ToLowerInvariant() : null)
                        .Any(h => h is not null && (h == domain || h.EndsWith("." + domain, StringComparison.Ordinal)));
                case CreatorRuleKind.Regex when regex is not null:
                    try
                    {
                        return regex.IsMatch(fileName);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return false; // a pathological pattern mustn't freeze the library load
                    }

                default:
                    return false;
            }
        }

        private static Regex? TryCompile(string pattern)
        {
            try
            {
                return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            }
            catch (ArgumentException)
            {
                return null; // an invalid pattern matches nothing; the rules editor validates before saving
            }
        }

        private static string Describe(CreatorRule rule) => rule.Kind switch
        {
            CreatorRuleKind.Prefix => $"file names starting with “{rule.Pattern}”",
            CreatorRuleKind.Folder => $"folder “{rule.Pattern}”",
            CreatorRuleKind.Domain => $"downloads from {rule.Pattern}",
            _ => $"file names matching “{rule.Pattern}”",
        };
    }
}
