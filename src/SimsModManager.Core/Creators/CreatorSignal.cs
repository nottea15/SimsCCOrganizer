namespace SimsModManager.Core.Creators;

/// <summary>A kind of clue about who made a file. <see cref="CreatorDetector"/> scores and combines them.</summary>
public enum CreatorSignal
{
    /// <summary>One of the user's own rules matched. Always wins.</summary>
    UserRule,

    /// <summary>The user moved this very file to the creator ("Move to…" in the review). Always wins.</summary>
    Assigned,

    /// <summary>The download URL names the creator ("patreon.com/simstrouble").</summary>
    SourceUrl,

    /// <summary>"[Peacemaker] Long Bob.package".</summary>
    BracketTag,

    /// <summary>"simsTrouble_WavyBob_Hair.package": the part before the first separator.</summary>
    FileNamePrefix,

    /// <summary>"BXBF Top by BANK42n.package": a name after a closing "by".</summary>
    ByLine,

    /// <summary>"simkoosMorningRoutineMug.package": a lower-case name glued to the item. Counts only when shared.</summary>
    GluedName,

    /// <summary>The file name starts with a creator the user confirmed ("simstroubleWavyBob.package").</summary>
    KnownCreator,

    /// <summary>Several files in the library carry the same name: more likely a creator than a one-off word.</summary>
    SharedName,

    /// <summary>A folder the file sits in is named after the creator.</summary>
    Folder,

    /// <summary>The zip the file was extracted from is named after the creator.</summary>
    ArchiveName,

    /// <summary>Most files extracted from the same zip are by this creator.</summary>
    SameArchive,
}
