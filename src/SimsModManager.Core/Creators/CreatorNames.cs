using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace SimsModManager.Core.Creators;

/// <summary>
/// Finding a creator's name in a file, folder or archive name. CC creators usually put their name first
/// ("simsTrouble_WavyBob_Hair", "Simpliciaty-Hair-Oleander", "[Peacemaker] Bob"), so the first token is a good
/// candidate when it isn't an ordinary word like "Hair" or "TS4". Pure; <see cref="CreatorDetector"/> scores it.
/// </summary>
public static partial class CreatorNames
{
    /// <summary>
    /// Tokens that describe the item, the game or the file, not who made it. A folder holding one of these
    /// ("Hair", "house_filing") is sorted by topic, so it never names a creator. Compared case-insensitively.
    /// </summary>
    private static readonly FrozenSet<string> Descriptive = new[]
    {
        // the game, file housekeeping
        "ts4", "s4", "sims", "sims4", "thesims4", "maxis", "tsr", "mod", "package", "merged", "merge", "test", "copy",
        "default", "override", "replacement", "update", "updated", "fixed", "fix", "final", "free", "custom", "other",
        // categories and item kinds
        "cas", "bb", "buy", "build", "hair", "hairs", "hat", "hats", "top", "tops", "bottom", "bottoms",
        "dress", "dresses", "outfit", "outfits", "shoes", "shoe", "boots", "gloves", "glove", "socks", "acc", "accessory", "accessories",
        "earrings", "necklace", "glasses", "makeup", "lipstick", "eyeliner", "eyeshadow", "blush", "brows",
        "eyebrows", "eyes", "eye", "eyelashes", "lashes", "skin", "skinblend", "skintone", "overlay", "tattoo",
        "tattoos", "nails", "beard", "body", "face", "preset", "presets", "slider", "sliders", "clothes", "clothing",
        "pose", "poses", "animation", "animations", "anim", "script", "scripts", "tuning", "trait", "traits",
        "career", "careers", "aspiration", "object", "objects", "furniture", "deco", "decor", "clutter", "sofa", "chair",
        "table", "bed", "lamp", "rug", "plant", "plants", "wall", "walls", "floor", "floors", "window", "door",
        "kitchen", "bathroom", "bedroom", "living", "lot", "lots", "house", "houses", "recolor", "recolors",
        "retexture", "gameplay", "cheats", "ui", "tray", "build-buy", "buildbuy", "createasim",
        // ages and genders
        "female", "male", "f", "m", "kids", "kid", "child", "toddler", "infant", "baby", "teen", "adult", "elder",
        "ya", "yf", "ym", "af", "am", "cf", "cm", "pf", "pm", "unisex",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Words that pad a folder name without meaning anything: "simsTrouble CC", "moonlitbuilds stuff".</summary>
    private static readonly FrozenSet<string> Filler = new[]
    {
        "cc", "mm", "mods", "stuff", "files", "folder", "new", "the", "my", "a", "an", "old", "misc", "set", "sets",
        "pack", "packs", "collection", "download", "downloads", "sorted", "unsorted", "creators", "creator", "various",
        "favorites", "favourites", "temp", "backup", "archive", "extracted", "zip", "zips", "packages", "by", "and",
        "mods_disabled", "disabled", "separated",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A name found in a file or archive name, and how it was written.</summary>
    public readonly record struct Found(string Name, CreatorSignal Signal, string Text);

    /// <summary>A bracket tag or the first token of <paramref name="fileName"/> (no folder, no extension).</summary>
    public static Found? FromFileName(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (BracketTag().Match(fileName) is { Success: true } bracket && IsPlausible(bracket.Groups["name"].Value.Trim()))
        {
            return new Found(bracket.Groups["name"].Value.Trim(), CreatorSignal.BracketTag, bracket.Value.Trim());
        }

        // An explicit "by Name" beats a first word, which may just be the item ("Simple_Sofa_by_Pierisim").
        if (ByLine().Match(fileName) is { Success: true } by && IsPlausible(by.Groups["name"].Value))
        {
            return new Found(by.Groups["name"].Value, CreatorSignal.ByLine, by.Value.Trim(' ', '_', '-'));
        }

        // A dot or apostrophe can be inside a name ("felixandre.house", "Sentate's") but not at its end.
        if (Prefix().Match(fileName) is { Success: true } prefix && prefix.Groups["name"].Value.TrimEnd('.', '\'') is var name
            && IsPlausible(name))
        {
            return new Found(name, CreatorSignal.FileNamePrefix, prefix.Value.Trim());
        }

        return null;
    }

    /// <summary>
    /// A lower-case run glued to a capitalised word: "simkoos" in "simkoosMorningRoutineMug". Weak on its own
    /// ("creativeBook" would give "creative"), so the detector uses it only when several files share it.
    /// </summary>
    public static Found? FromGluedName(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return GluedName().Match(fileName) is { Success: true } glued && IsPlausible(glued.Groups["name"].Value)
            ? new Found(glued.Groups["name"].Value, CreatorSignal.GluedName, glued.Groups["name"].Value + "…")
            : null;
    }

    /// <summary>
    /// The creator a folder is named after: one plausible word once filler is dropped ("simsTrouble CC" →
    /// simsTrouble), a by-line ("… by MAX20"), or the creator before a set name ("Aliaska - Slow August",
    /// "VALIA_Cozy_Cabin_Bedroom"). Null for topic folders ("Hair", "house_filing"), loose phrases, or odd characters.
    /// "LC - Coastal Granddaughter" gives the initials "LC"; the detector never trusts those alone (<see cref="IsShortName"/>).
    /// </summary>
    public static string? FromFolderName(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!FolderName().IsMatch(folder))
        {
            return null;
        }

        var tokens = folder.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (!tokens.Any(Descriptive.Contains) && tokens.Where(t => !Filler.Contains(t)).ToList() is [var single] && IsPlausible(single))
        {
            return single;
        }

        if (ByLine().Match(folder) is { Success: true } by && IsPlausible(by.Groups["name"].Value))
        {
            return by.Groups["name"].Value;
        }

        // A spaced dash makes a two-word name unambiguous ("Charly Pancakes - SLEEPYHEAD"); three words are a phrase.
        if (CreatorThenSet().Match(folder) is { Success: true } set
            && set.Groups["name"].Value.Trim() is var name
            && name.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: <= 2 } words
            && !words.Any(w => Descriptive.Contains(w) || Filler.Contains(w))
            && (IsPlausible(name) || IsShortName(name)))
        {
            return name;
        }

        // "VALIA_Cozy_Cabin_Bedroom": the first token, as in file names. A bare hyphen isn't a separator here,
        // because folder names often hyphenate the creator itself ("Leaf-Motif Botanic Boudoir").
        return UnderscoreFirst().Match(folder) is { Success: true } first && IsPlausible(first.Groups["name"].Value)
            ? first.Groups["name"].Value
            : null;
    }

    /// <summary>
    /// Two capitals before a separator or in brackets ("LC - Pool Float", "PC-TS4-…", "[LS] Jars"): often a
    /// creator's initials, but too short to be sure. The detector uses them only when several files share them.
    /// </summary>
    public static Found? FromShortPrefix(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (ShortBracket().Match(fileName) is { Success: true } bracket && IsShortName(bracket.Groups["name"].Value))
        {
            return new Found(bracket.Groups["name"].Value, CreatorSignal.BracketTag, bracket.Value.Trim());
        }

        return ShortPrefixTag().Match(fileName) is { Success: true } prefix && IsShortName(prefix.Groups["name"].Value)
            ? new Found(prefix.Groups["name"].Value, CreatorSignal.FileNamePrefix, prefix.Value.Trim())
            : null;
    }

    /// <summary>Two capitals that aren't an age, category or filler code ("LC", not "YF", "BB", "CC").</summary>
    public static bool IsShortName(string name) =>
        name.Length == 2 && name.All(char.IsUpper) && !Descriptive.Contains(name) && !Filler.Contains(name);

    /// <summary>
    /// <paramref name="name"/> without an item number or a category word glued to its end ("ShakeProductions969",
    /// "ShakeProductionsS072302" → ShakeProductions; "GCSHat" → GCS), or null when there is none or what remains
    /// isn't a plausible name. Only a candidate: "bbygyal123" is a whole name, so the detector uses a stem only when
    /// several different names share it.
    /// </summary>
    public static string? StemOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var stem = ItemNumberSuffix().Match(name) is { Success: true } numbered
            ? numbered.Groups["stem"].Value
            : WithoutCategoryWord(name);
        return stem is not null && stem.Length < name.Length && IsPlausible(stem) ? stem : null;
    }

    /// <summary>"GCSHat" → "GCS": the last capitalised word, when it is a category word.</summary>
    private static string? WithoutCategoryWord(string name)
    {
        var start = name.Length;
        while (start > 0 && char.IsLower(name[start - 1]))
        {
            start--;
        }

        return start > 1 && start < name.Length && char.IsUpper(name[start - 1]) && Descriptive.Contains(name[(start - 1)..])
            ? name[..(start - 1)]
            : null;
    }

    public static bool IsPlausible(string name) =>
        name.Length is >= 3 and <= 32 &&
        name.Any(char.IsLetter) &&
        !Descriptive.Contains(name) &&
        !Filler.Contains(name) &&
        !VersionLike().IsMatch(name);

    /// <summary>Case-insensitive identity: "simsTrouble" and "SIMSTROUBLE" are the same creator.</summary>
    public static string KeyOf(string name) => name.Trim().ToUpperInvariant();

    // Both separators, whatever OS the tests run on: relative paths from the index always use '\'.
    public static string FileNameWithoutExtension(string path)
    {
        var start = path.LastIndexOfAny(['\\', '/']) + 1;
        var end = path.LastIndexOf('.');
        return end > start ? path[start..end] : path[start..];
    }

    /// <summary>"[Peacemaker] Bob" or "(Peacemaker) Bob".</summary>
    [GeneratedRegex(@"^\s*[\[\(](?<name>[^\]\)]{1,40})[\]\)]")]
    private static partial Regex BracketTag();

    /// <summary>
    /// The first token, when an underscore or hyphen follows it: "simsTrouble_Wavy", "Simpliciaty-Hair",
    /// "Peacemaker - Bob". Letters, digits, dots and apostrophes only, so "TS4 Hair" (a space) isn't split. Symbols
    /// before it are skipped: "!" and "~" are how people sort a mod to the top of a folder ("!LittleMsSam_…").
    /// </summary>
    [GeneratedRegex(@"^[\s!~_+#@.-]*(?<name>[\p{L}\p{N}][\p{L}\p{N}.']*)\s*(?:_|-)")]
    private static partial Regex Prefix();

    /// <summary>
    /// "Top by BANK42n", "Sofa_by_Pierisim", "Tattoos_byOverkillsimmer": "by" as its own word (or glued to a
    /// capitalised name), then one name, at the very end.
    /// </summary>
    [GeneratedRegex(@"(?:^|[\s_-])(?:[bB][yY][\s_-]+|by(?=\p{Lu}))(?<name>[\p{L}\p{N}][\p{L}\p{N}.']*)\s*$")]
    private static partial Regex ByLine();

    /// <summary>"simkoosMorning…": lower-case letters, then an upper-case one.</summary>
    [GeneratedRegex(@"^(?<name>\p{Ll}{3,24})\p{Lu}")]
    private static partial Regex GluedName();

    /// <summary>Letters, digits and simple separators only: "clothes&amp;hair" or "New folder (2)" aren't names.</summary>
    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N}.' _-]{1,80}$")]
    private static partial Regex FolderName();

    /// <summary>"Aliaska - Slow August": a name, a dash with spaces around it, then the set.</summary>
    [GeneratedRegex(@"^(?<name>[\p{L}\p{N}][\p{L}\p{N}.' ]*?)\s+-\s+\S")]
    private static partial Regex CreatorThenSet();

    /// <summary>"VALIA_Cozy_Cabin": the first token, then an underscore.</summary>
    [GeneratedRegex(@"^(?<name>[\p{L}\p{N}][\p{L}\p{N}.']*)_")]
    private static partial Regex UnderscoreFirst();

    [GeneratedRegex(@"^\s*[\[\(](?<name>\p{Lu}{2})[\]\)]")]
    private static partial Regex ShortBracket();

    [GeneratedRegex(@"^[\s!~_+#@.-]*(?<name>\p{Lu}{2})\s*[_-]")]
    private static partial Regex ShortPrefixTag();

    /// <summary>"ShakeProductions969", "ShakeProductionsS072302": a name, then an item number (maybe after a capital).</summary>
    [GeneratedRegex(@"^(?<stem>.*?\p{L})\p{Lu}?\d+$")]
    private static partial Regex ItemNumberSuffix();

    /// <summary>"v2", "V1.3", "2023": versions and years, never names.</summary>
    [GeneratedRegex(@"^(?:[vV]\d[\d.]*|\d+)$")]
    private static partial Regex VersionLike();
}
