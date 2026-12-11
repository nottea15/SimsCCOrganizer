using System.Text.RegularExpressions;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Data;
using SimsModManager.Core.Files;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Duplicates;

/// <summary>
/// Picks which copy of a duplicate stays, by a <see cref="KeepRule"/>. Every rule starts with "the game loads it"
/// (enabled, no placement problem), so a rule can never keep a copy that doesn't load and trash the one that does;
/// then a package stays beside its same-named script mod when that script's copy is kept (they must stay together).
/// Every rule ends with the same tie-breakers (enabled before disabled, then the path), so the pick is stable: the
/// screen and the plan always agree.
/// </summary>
public static partial class DuplicateRanking
{
    /// <param name="files">The copies of one set.</param>
    /// <param name="rule">The screen's Keep rule.</param>
    /// <param name="keptScripts">
    /// <see cref="PairKey"/>s of the script mods being kept (from the script sets, ranked first); a package copy beside
    /// one of them wins.
    /// <param name="names">The library's category names: a renamed category's folder is the organized one.</param>
    /// </param>
    public static IndexedFile Pick(IReadOnlyList<IndexedFile> files, KeepRule rule, IReadOnlySet<string>? keptScripts = null, CategoryCatalog? names = null)
    {
        if (files.Count == 0)
        {
            throw new ArgumentException("A duplicate set has at least one file.", nameof(files));
        }

        var first = files.OrderBy(f => !Loads(f))
            .ThenBy(f => keptScripts is null || f.Kind != FileKind.Package || !keptScripts.Contains(PairKey(f)));
        var ordered = rule switch
        {
            KeepRule.OrganizedFolder => first.ThenBy(f => !IsOrganized(f, names)).ThenBy(f => IsCopyName(f.RelativePath)).ThenBy(f => f.Disabled).ThenByDescending(f => f.LastWriteUtc),
            KeepRule.Newest => first.ThenByDescending(f => f.LastWriteUtc).ThenBy(f => IsCopyName(f.RelativePath)).ThenBy(f => f.Disabled).ThenBy(f => !IsOrganized(f, names)),
            _ => first.ThenBy(f => IsCopyName(f.RelativePath)).ThenBy(f => f.Disabled).ThenBy(f => !IsOrganized(f, names)).ThenByDescending(f => f.LastWriteUtc),
        };

        return ordered.ThenBy(f => f.Disabled).ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).First();
    }

    /// <summary>
    /// The newest copy, for the "Keep newest" button: what the user asked for, even when it doesn't load (the card
    /// shows that). Ties break like every rule.
    /// </summary>
    public static IndexedFile Newest(IReadOnlyList<IndexedFile> files)
    {
        if (files.Count == 0)
        {
            throw new ArgumentException("A duplicate set has at least one file.", nameof(files));
        }

        return files.OrderByDescending(f => f.LastWriteUtc).ThenBy(f => !Loads(f)).ThenBy(f => f.Disabled)
            .ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).First();
    }

    /// <summary>The game loads it: enabled and placed where it's read (not too deep, not a misplaced tray file…).</summary>
    public static bool Loads(IndexedFile file) => !file.Disabled && (file.Problems & ModScanner.Placement) == 0;

    /// <summary>Same for a script mod and its same-named package in one folder: "x.ts4script" pairs with "x.package".</summary>
    public static string PairKey(IndexedFile file) =>
        (file.Disabled ? "D|" : "M|") + IdentityKey.Of(Path.ChangeExtension(file.RelativePath, null));

    /// <summary>
    /// Named like a copy Windows or a browser made: "x (2).package", "x(1).package", "x - Copy.package",
    /// "x - Copy (3).package", "x copy.package", "x_copy.package". Version numbers ("x_v2") are not copies.
    /// </summary>
    public static bool IsCopyName(string path) => CopySuffix().IsMatch(Path.GetFileNameWithoutExtension(path));

    /// <summary>
    /// Already where Organize puts things: enabled, loaded by the game (no placement problem) and inside a folder
    /// named after its category ("Create-a-Sim\…", or the name the user gave it), which every built-in folder template produces.
    /// </summary>
    public static bool IsOrganized(IndexedFile file, CategoryCatalog? names = null)
    {
        if (file.Disabled || (file.Problems & ModScanner.Placement) != 0)
        {
            return false;
        }

        var folder = (names ?? CategoryCatalog.Default).FolderOf(file.Classification.Category);
        var segments = Path.GetDirectoryName(file.RelativePath)?.Split(Path.DirectorySeparatorChar) ?? [];
        return segments.Contains(folder, StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"(?:\s*\(\d+\)|\s+-\s+copy(?:\s*\(\d+\))?|[\s_]copy(?:\s*\d+)?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CopySuffix();
}
