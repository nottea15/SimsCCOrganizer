namespace SimsModManager.Core.Merging;

/// <summary>
/// manifest.json beside a merge's originals.zip: enough to unmerge with the archive alone, should the index be
/// lost. Paths are root-relative ("Mods\CAS\hair.package"); hashes are <see cref="Files.ContentHasher"/>'s.
/// </summary>
public sealed record MergeManifest(
    int Version,
    string Key,
    DateTime CreatedUtc,
    string MergedPath,
    string MergedHash,
    CollisionPolicy Policy,
    IReadOnlyList<MergeManifestFile> Originals)
{
    public const int CurrentVersion = 1;
    public const string FileName = "manifest.json";
    public const string ArchiveName = "originals.zip";
}
