namespace SimsModManager.Core.Data;

/// <summary>
/// A merge as the index remembers it: its folder under the app's merges folder (<paramref name="Key"/>), the batch
/// that ran it, where it put the merged file (root-relative) and that file's hash, and the originals.
/// </summary>
public sealed record MergeRecord(
    long Id,
    string Key,
    long? OperationId,
    string MergedPath,
    string MergedHash,
    long MergedSize,
    DateTime CreatedUtc,
    IReadOnlyList<MergeFileRecord> Files)
{
    public long OriginalBytes => Files.Sum(f => f.SizeBytes);
}
