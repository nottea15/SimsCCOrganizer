namespace SimsModManager.TestKit;

/// <summary>
/// A unique folder under %TEMP% that deletes itself on Dispose. Tests do all file IO in here, never in a
/// real Sims 4 folder (CLAUDE.md rule 1). <c>using var temp = new TempDirectory();</c>
/// </summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "smm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A lingering handle (e.g. antivirus scanning the file) shouldn't fail the test run; %TEMP% gets cleaned eventually.
        }
    }
}
