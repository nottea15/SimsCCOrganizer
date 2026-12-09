using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Data;

/// <summary>
/// A file as stored in the index (the DB counterpart of <see cref="ModFile"/>, without the resource list).
/// <c>FirstSeenUtc</c> is when a scan first found it: the "date added" the library sorts by.
/// </summary>
public sealed record IndexedFile(
    long Id,
    string RelativePath,
    long SizeBytes,
    DateTime LastWriteUtc,
    FileKind Kind,
    int Depth,
    string? ContentHash,
    FileClassification Classification,
    FileProblems Problems,
    string? Error,
    long? CreatorId,
    DateTime FirstSeenUtc);

/// <summary>How many resources of one type a package holds (the details panel's "package contents").</summary>
public sealed record ResourceTypeCount(uint Type, int Count);

/// <summary>Number and total size of live files per category (and CAS subcategory).</summary>
public sealed record CategoryCount(Category Category, CasSubcategory? CasSubcategory, int Files, long SizeBytes);

/// <summary>Identical files (same hash and size) in the index.</summary>
public sealed record LibraryDuplicateGroup(string ContentHash, long SizeBytes, IReadOnlyList<IndexedFile> Files);

/// <summary>A resource key in more than one loaded package with different content.</summary>
public sealed record LibraryConflict(Tgi Key, IReadOnlyList<IndexedFile> Files);

/// <summary>One indexed Sims 4 folder.</summary>
public sealed record LibraryInfo(long Id, string RootPath, int MaxPackageDepth, int IndexVersion, DateTime? LastScanUtc);

/// <summary>What the incremental scan needs to decide whether a file changed since it was last inspected.</summary>
internal sealed record KnownFile(long SizeBytes, DateTime LastWriteUtc, string? ContentHash, FileProblems Problems);
