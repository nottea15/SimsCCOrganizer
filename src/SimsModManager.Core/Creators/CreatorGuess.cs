namespace SimsModManager.Core.Creators;

/// <summary>Where a creator guess came from, shown as evidence in the details panel.</summary>
public enum CreatorEvidence
{
    /// <summary>"simsTrouble_WavyBob_Hair.package": the part before the first separator.</summary>
    FileNamePrefix,

    /// <summary>"[Peacemaker] Long Hair.package": a bracketed tag at the start of the name.</summary>
    BracketTag,
}

/// <summary>
/// A best guess at who made a file, from its name alone. Phase 7's creator detection (download source, folders,
/// user rules, scoring) replaces this; until then it's what groups the library by creator.
/// </summary>
public sealed record CreatorGuess(string Name, CreatorEvidence Evidence)
{
    /// <summary>Case-insensitive identity: "simsTrouble" and "SimsTrouble" are the same creator.</summary>
    public string Key { get; } = Name.ToUpperInvariant();
}
