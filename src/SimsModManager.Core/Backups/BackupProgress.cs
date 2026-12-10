namespace SimsModManager.Core.Backups;

/// <summary>How far a backup is: bytes copied into the zip of the total to copy.</summary>
public sealed record BackupProgress(long BytesDone, long BytesTotal, int FilesDone, int FilesTotal)
{
    public double Fraction => BytesTotal <= 0 ? 1 : Math.Clamp((double)BytesDone / BytesTotal, 0, 1);
}
