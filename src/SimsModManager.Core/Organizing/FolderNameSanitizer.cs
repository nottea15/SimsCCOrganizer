using System.Globalization;
using System.Text;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// Makes any text (a creator's name, a pattern's words) safe as one Windows folder name. Creator names come from
/// other people's file names and download pages, so they can hold anything. Pure.
/// </summary>
public static class FolderNameSanitizer
{
    /// <summary>
    /// Longest folder name we create. Windows allows 255, but every level adds to the full path, and deep CC paths
    /// already run long; a creator's name is never this long in practice.
    /// </summary>
    public const int MaxLength = 64;

    /// <summary>Device names Windows reserves in every folder, with or without an extension ("CON", "aux.txt").</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// <paramref name="name"/> as a folder name, or null when nothing usable is left (no letter or digit).
    /// Separators (<c>/ \ : |</c>) become a dash so words stay apart ("Build/Buy" → "Build-Buy"); <c>&lt; &gt; " ? *</c>
    /// are dropped; control characters and runs of spaces become one space; trailing dots and spaces go, because
    /// Windows drops them silently (two different names would then collide); reserved device names get a "_".
    /// </summary>
    public static string? Sanitize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormC)) // one spelling of "é", whichever way it was typed
        {
            switch (c)
            {
                case '/' or '\\' or ':' or '|':
                    text.Append('-');
                    break;
                case '<' or '>' or '"' or '?' or '*':
                    break;
                default:
                    text.Append(char.IsControl(c) ? ' ' : c);
                    break;
            }
        }

        var result = Tidy(string.Join(' ', text.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        if (!result.Any(char.IsLetterOrDigit))
        {
            return null;
        }

        result = Tidy(Cut(result));
        return IsReserved(result) ? Escape(result) : result;
    }

    /// <summary>True for "CON", "nul", "COM1", "AUX.txt" and the like.</summary>
    public static bool IsReserved(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        return Reserved.Contains((dot < 0 ? name : name[..dot]).TrimEnd());
    }

    private static string Tidy(string name) => name.Trim().TrimEnd('.', ' ');

    /// <summary>"AUX.txt" → "AUX_.txt": the name stays recognisable.</summary>
    private static string Escape(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? name + "_" : name[..dot] + "_" + name[dot..];
    }

    /// <summary>At most <see cref="MaxLength"/> characters, never splitting an emoji or an accented letter.</summary>
    private static string Cut(string name)
    {
        if (name.Length <= MaxLength)
        {
            return name;
        }

        var length = 0;
        while (length < name.Length && length + StringInfo.GetNextTextElementLength(name, length) is var next && next <= MaxLength)
        {
            length = next;
        }

        return name[..length];
    }
}
