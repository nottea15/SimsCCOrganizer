namespace SimsModManager.Core.Creators;

/// <summary>What a <see cref="CreatorRule"/> matches. Stored by name in <c>creator_rules.kind</c>.</summary>
public enum CreatorRuleKind
{
    /// <summary>The file name starts with the pattern ("xyz_"), ignoring case.</summary>
    Prefix,

    /// <summary>A .NET regular expression on the file name (no folder), ignoring case.</summary>
    Regex,

    /// <summary>The download site's host is the pattern or ends with "." + it ("simstrouble.tumblr.com").</summary>
    Domain,

    /// <summary>One of the file's folders is named the pattern, ignoring case.</summary>
    Folder,

    /// <summary>A detected name that means another creator ("velvetcc" → "Velvet CC"): from Rename and Merge into.</summary>
    Alias,

    /// <summary>
    /// The file with exactly this name, ignoring case ("PP_x_bella_lace_dress.package"): the review's "Move to…".
    /// Checked before every other rule. By name, not path, so it survives rescans, organizing and moving by hand.
    /// </summary>
    FileName,
}

/// <summary>"Files matching <see cref="Pattern"/> are by <see cref="Creator"/>." Higher <see cref="Priority"/> wins.</summary>
public sealed record CreatorRule(CreatorRuleKind Kind, string Pattern, string Creator, int Priority = 0);
