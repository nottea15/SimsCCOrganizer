using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// A folder pattern under Mods, like <c>{Category}/{Creator}</c> or a custom <c>CC/{Creator} Stuff</c>: each level
/// is literal words and tokens (<see cref="FolderToken"/>). <see cref="Render"/> turns one file's values into safe
/// folder names. Pure; the organize planner decides which files a template places (tray files, scripts and
/// Resource.cfg follow their own rules).
/// </summary>
/// <remarks>
/// A class rather than a record: a record's generated equality would compare the segment list by reference, so two
/// parses of the same pattern would differ. Equality here is the normalized <see cref="Pattern"/>.
/// </remarks>
public sealed class FolderTemplate : IEquatable<FolderTemplate>
{
    /// <summary>
    /// At most this many levels: the game's default package depth (Resource.cfg). The organize validator still
    /// checks each file against the library's real limit.
    /// </summary>
    public const int MaxDepth = 5;

    // Declared before the built-ins below: static initializers run in text order, and those call Parse.
    private static readonly Dictionary<string, FolderToken> TokenNames =
        Enum.GetValues<FolderToken>().ToDictionary(t => t.ToString(), StringComparer.OrdinalIgnoreCase);

    private readonly IReadOnlyList<IReadOnlyList<Part>> _segments;

    private FolderTemplate(IReadOnlyList<IReadOnlyList<Part>> segments)
    {
        _segments = segments;
        Pattern = string.Join('/', segments.Select(s => string.Concat(s.Select(p => p.Token is { } t ? "{" + t + "}" : p.Literal))));
        DisplayName = string.Join(" / ", segments.Select(s => string.Concat(s.Select(p => p.Token is { } t ? DisplayNameOf(t) : p.Literal))));
        Tokens = [.. segments.SelectMany(s => s).Select(p => p.Token).OfType<FolderToken>().Distinct()];
    }

    /// <summary>"Category / Creator" (mockup: "Browse by type first, then by who made it"). Recommended.</summary>
    public static FolderTemplate CategoryCreator { get; } = Parse("{Category}/{Creator}");

    /// <summary>"Creator / Category": one folder per creator.</summary>
    public static FolderTemplate CreatorCategory { get; } = Parse("{Creator}/{Category}");

    /// <summary>"Category / Subcategory": ignores creators.</summary>
    public static FolderTemplate CategorySubcategory { get; } = Parse("{Category}/{Subcategory}");

    /// <summary>
    /// "Category_Subcategory / Creator": one flat level of short-named types (<c>CAS_Hair</c>, <c>CAS_Tops</c>,
    /// <c>BB</c>), then the creator. Fewer levels than <see cref="CategorySubcategory"/> plus creators.
    /// </summary>
    public static FolderTemplate FlatCategoryCreator { get; } = Parse("{Cat}_{Subcategory}/{Creator}");

    /// <summary>The template cards of the organize screen, in order.</summary>
    public static IReadOnlyList<FolderTemplate> BuiltIn { get; } = [CategoryCreator, CreatorCategory, CategorySubcategory, FlatCategoryCreator];

    /// <summary>The normalized pattern: <c>{Category}/{Creator}</c>, without "Mods/" or trailing slashes.</summary>
    public string Pattern { get; }

    /// <summary>For template cards: "Category / Creator", "CC / Creator Stuff".</summary>
    public string DisplayName { get; }

    /// <summary>The tokens the pattern uses, in order (to know, e.g., whether creators matter for it).</summary>
    public IReadOnlyList<FolderToken> Tokens { get; }

    /// <summary>
    /// The folders for one file, outermost first, each a safe folder name. A level whose tokens have no value and
    /// that has no words of its own is left out ("Build-Buy" for a template with <c>{Subcategory}</c>: Build/Buy has
    /// none yet). A joiner between two tokens (only <c>_ - . + &amp; ~</c> and spaces) goes when either token has no
    /// value: <c>{Cat}_{Subcategory}</c> gives "BB", not "BB_". Other words always stay, so the "] " of
    /// <c>[{Cat}] {Subcategory}</c> still closes its bracket.
    /// </summary>
    public IReadOnlyList<string> Render(FolderValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var folders = new List<string>(_segments.Count);
        foreach (var segment in _segments)
        {
            var text = new StringBuilder();
            for (var i = 0; i < segment.Count; i++)
            {
                if (segment[i].Token is { } token)
                {
                    text.Append(ValueOf(token, values));
                }
                else if (!IsSeparator(segment, i) || (HasValue(segment[i - 1], values) && HasValue(segment[i + 1], values)))
                {
                    text.Append(segment[i].Literal);
                }
            }

            if (FolderNameSanitizer.Sanitize(text.ToString()) is { } name)
            {
                folders.Add(name);
            }
        }

        return folders;
    }

    /// <summary>Parses a pattern; throws <see cref="FormatException"/> with the reason if it isn't valid.</summary>
    public static FolderTemplate Parse(string pattern) =>
        TryParse(pattern, out var template, out var error) ? template : throw new FormatException(error);

    /// <summary>
    /// Parses a pattern the user typed. "Mods/" in front, "\" for "/", spaces around levels and a trailing slash
    /// are all fine. On failure, <paramref name="error"/> says what to change, in words the pattern box can show.
    /// </summary>
    public static bool TryParse(string? pattern, [NotNullWhen(true)] out FolderTemplate? template, [NotNullWhen(false)] out string? error)
    {
        template = null;
        var text = (pattern ?? "").Trim();
        if (text.StartsWith('/') || text.StartsWith('\\') || (text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':'))
        {
            error = "The pattern is a folder inside Mods, not a full path.";
            return false;
        }

        var levels = text.Split('/', '\\').Select(s => s.Trim()).ToList();
        if (levels is [var first, ..] && first.Equals("Mods", StringComparison.OrdinalIgnoreCase))
        {
            levels.RemoveAt(0);
        }

        while (levels is [.., ""])
        {
            levels.RemoveAt(levels.Count - 1);
        }

        if (levels.Count > MaxDepth)
        {
            error = $"At most {MaxDepth} folders deep: the game ignores packages deeper than that.";
            return false;
        }

        var segments = new List<IReadOnlyList<Part>>(levels.Count);
        foreach (var level in levels)
        {
            if (!TryParseLevel(level, out var parts, out error))
            {
                return false;
            }

            segments.Add(parts);
        }

        if (segments is [[{ Token: null, Literal: { } head }], ..] && head.Equals("Tray", StringComparison.OrdinalIgnoreCase))
        {
            error = "Tray files have their own folder; the pattern is for Mods.";
            return false;
        }

        template = new FolderTemplate(segments);
        error = null;
        return true;
    }

    public bool Equals(FolderTemplate? other) => other is not null && string.Equals(Pattern, other.Pattern, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as FolderTemplate);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Pattern);

    public override string ToString() => Pattern;

    // Only joining characters, with a token on both sides: "_" in {Cat}_{Subcategory}, " - " in {Creator} - {Category}.
    private static bool IsSeparator(IReadOnlyList<Part> segment, int i) =>
        i > 0 && i < segment.Count - 1 && segment[i - 1].Token is not null && segment[i + 1].Token is not null
        && segment[i].Literal is { } words && words.All(c => c is '_' or '-' or '.' or '+' or '&' or '~' or ' ');

    private static bool HasValue(Part part, FolderValues values) =>
        part.Token is { } token && !string.IsNullOrWhiteSpace(ValueOf(token, values));

    // {Cat} reads as "Category" on a card: it is the same thing, shorter.
    private static string DisplayNameOf(FolderToken token) => token == FolderToken.Cat ? "Category" : token.ToString();

    private static string? ValueOf(FolderToken token, FolderValues values) => token switch
    {
        FolderToken.Category => values.Category,
        FolderToken.Cat => values.CategoryShort,
        FolderToken.Subcategory => values.Subcategory,
        _ => values.Creator,
    };

    private static bool TryParseLevel(string level, out IReadOnlyList<Part> parts, [NotNullWhen(false)] out string? error)
    {
        var list = new List<Part>();
        parts = list;
        switch (level)
        {
            case "":
                error = "A folder name is empty.";
                return false;
            case "..":
                error = "“..” would leave the Mods folder.";
                return false;
            case ".":
                error = "“.” isn't a folder name.";
                return false;
        }

        var literal = new StringBuilder();
        for (var i = 0; i < level.Length; i++)
        {
            var c = level[i];
            if (c == '{')
            {
                var close = level.IndexOf('}', i + 1);
                if (close < 0)
                {
                    error = "A “{” has no closing “}”.";
                    return false;
                }

                var name = level[(i + 1)..close];
                if (!TokenNames.TryGetValue(name.Trim(), out var token))
                {
                    error = $"“{{{name}}}” isn't a folder token. Use {{Category}}, {{Cat}} (short: CAS, BB…), {{Subcategory}} or {{Creator}}.";
                    return false;
                }

                if (literal.Length == 0 && list is [.., { Token: { } previous }])
                {
                    error = $"Put something between {{{previous}}} and {{{token}}}, or each in its own folder.";
                    return false;
                }

                Flush(list, literal);
                list.Add(new Part(null, token));
                i = close;
            }
            else if (c == '}')
            {
                error = "A “}” has no opening “{”.";
                return false;
            }
            else if (c is '<' or '>' or ':' or '"' or '|' or '?' or '*' || char.IsControl(c))
            {
                error = $"“{c}” can't be in a folder name.";
                return false;
            }
            else
            {
                literal.Append(c);
            }
        }

        Flush(list, literal);
        if (list is [{ Token: null, Literal: { } words }])
        {
            if (FolderNameSanitizer.IsReserved(words))
            {
                error = $"“{words}” is reserved by Windows.";
                return false;
            }

            if (FolderNameSanitizer.Sanitize(words) is not { } safe)
            {
                error = $"“{words}” isn't a folder name.";
                return false;
            }

            if (safe != words)
            {
                error = $"“{words}” would be saved as “{safe}”.";
                return false;
            }
        }

        error = null;
        return true;
    }

    private static void Flush(List<Part> parts, StringBuilder literal)
    {
        if (literal.Length > 0)
        {
            parts.Add(new Part(literal.ToString(), null));
            literal.Clear();
        }
    }

    /// <summary>Words or a token; exactly one is set.</summary>
    private readonly record struct Part(string? Literal, FolderToken? Token);
}
