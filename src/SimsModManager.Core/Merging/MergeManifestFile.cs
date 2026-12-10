namespace SimsModManager.Core.Merging;

/// <summary>One original in a merge's manifest, with how many of its resources the merged file took from it.</summary>
public sealed record MergeManifestFile(string Path, string Hash, long Size, int ResourcesTaken);
