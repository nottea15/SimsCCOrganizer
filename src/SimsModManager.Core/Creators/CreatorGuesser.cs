using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace SimsModManager.Core.Creators;

/// <summary>
/// Guesses a file's creator from its file name. CC creators usually put their name first
/// ("simsTrouble_WavyBob_Hair", "Simpliciaty-Hair-Oleander", "[Peacemaker] Bob"), so the first token is a
/// good guess when it isn't an ordinary word like "Hair" or "TS4". Pure and cheap: runs for every file each time
/// the library loads, so nothing is stored. Deliberately simple; Phase 7 replaces it with scored detection.
/// </summary>
public static partial class CreatorGuesser
{
    /// <summary>
    /// Leading tokens that describe the item, the game or the file, not who made it. Compared case-insensitively.
    /// Missing a word here only means a wrong group until Phase 7, so the list covers the common cases, not all.
    /// </summary>
    private static readonly FrozenSet<string> NotACreator = new[]
    {
        // the game, mods in general, file housekeeping
        "ts4", "s4", "sims", "sims4", "thesims4", "cc", "mm", "maxis", "mod", "mods", "package", "merged", "merge",
        "new", "the", "my", "a", "an", "old", "test", "copy", "default", "override", "replacement", "update",
        "updated", "fixed", "fix", "final", "free", "custom", "misc", "other", "set", "pack", "collection",
        // categories and item kinds
        "cas", "bb", "buy", "build", "hair", "hairs", "hat", "hats", "top", "tops", "bottom", "bottoms",
        "dress", "dresses", "outfit", "outfits", "shoes", "shoe", "boots", "acc", "accessory", "accessories",
        "earrings", "necklace", "glasses", "makeup", "lipstick", "eyeliner", "eyeshadow", "blush", "brows",
        "eyebrows", "eyes", "eye", "eyelashes", "lashes", "skin", "skinblend", "skintone", "overlay", "tattoo",
        "tattoos", "nails", "beard", "body", "face", "preset", "slider", "sliders", "clothes", "clothing",
        "pose", "poses", "animation", "animations", "anim", "script", "scripts", "tuning", "trait", "traits",
        "career", "aspiration", "object", "objects", "furniture", "deco", "decor", "clutter", "sofa", "chair",
        "table", "bed", "lamp", "rug", "plant", "plants", "wall", "walls", "floor", "floors", "window", "door",
        "kitchen", "bathroom", "bedroom", "living", "lot", "house", "recolor", "recolors", "retexture",
        // ages and genders
        "female", "male", "f", "m", "kids", "kid", "child", "toddler", "infant", "baby", "teen", "adult", "elder",
        "ya", "yf", "ym", "af", "am", "cf", "cm", "pf", "pm", "unisex",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static CreatorGuess? Guess(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var name = FileNameWithoutExtension(relativePath);

        if (BracketTag().Match(name) is { Success: true } bracket && IsPlausible(bracket.Groups["name"].Value.Trim()))
        {
            return new CreatorGuess(bracket.Groups["name"].Value.Trim(), CreatorEvidence.BracketTag);
        }

        if (Prefix().Match(name) is { Success: true } prefix && IsPlausible(prefix.Groups["name"].Value))
        {
            return new CreatorGuess(prefix.Groups["name"].Value, CreatorEvidence.FileNamePrefix);
        }

        return null;
    }

    // Both separators, whatever OS the tests run on: relative paths from the index always use '\'.
    private static string FileNameWithoutExtension(string path)
    {
        var start = path.LastIndexOfAny(['\\', '/']) + 1;
        var end = path.LastIndexOf('.');
        return end > start ? path[start..end] : path[start..];
    }

    private static bool IsPlausible(string name) =>
        name.Length is >= 3 and <= 32 &&
        name.Any(char.IsLetter) &&
        !NotACreator.Contains(name) &&
        !VersionLike().IsMatch(name);

    /// <summary>"[Peacemaker] Bob" or "(Peacemaker) Bob".</summary>
    [GeneratedRegex(@"^\s*[\[\(](?<name>[^\]\)]{1,40})[\]\)]")]
    private static partial Regex BracketTag();

    /// <summary>
    /// The first token, when an underscore or hyphen follows it: "simsTrouble_Wavy", "Simpliciaty-Hair",
    /// "Peacemaker - Bob". Letters, digits, dots and apostrophes only, so "TS4 Hair" (a space) isn't split.
    /// </summary>
    [GeneratedRegex(@"^(?<name>[\p{L}\p{N}][\p{L}\p{N}.']*)\s*(?:_|-)")]
    private static partial Regex Prefix();

    /// <summary>"v2", "V1.3", "2023": versions and years, never names.</summary>
    [GeneratedRegex(@"^(?:[vV]\d[\d.]*|\d+)$")]
    private static partial Regex VersionLike();
}
