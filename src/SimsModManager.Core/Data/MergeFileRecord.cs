namespace SimsModManager.Core.Data;

/// <summary>One original in a merge: where it was (root-relative, "Mods\CAS\hair.package") and its exact bytes' hash.</summary>
public sealed record MergeFileRecord(string RelativePath, string ContentHash, long SizeBytes);
