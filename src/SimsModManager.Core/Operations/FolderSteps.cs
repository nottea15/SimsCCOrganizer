using SimsModManager.Core.Game;

namespace SimsModManager.Core.Operations;

/// <summary>
/// CreateDirectory steps for folders that don't exist yet, parents before children, each once. Folders are
/// root-relative ("Mods\Create-a-Sim"); <paramref name="exists"/> answers for those (the disk, or a test's).
/// </summary>
internal sealed class FolderSteps(Func<string, bool> exists)
{
    private readonly HashSet<string> _planned = new(StringComparer.OrdinalIgnoreCase);

    public static FolderSteps OnDisk(GamePaths paths) => new(folder => Directory.Exists(Path.Combine(paths.Root, folder)));

    public List<PlannedStep> Steps { get; } = [];

    public void Ensure(string? folder)
    {
        if (string.IsNullOrEmpty(folder) || _planned.Contains(folder) || exists(folder))
        {
            return;
        }

        Ensure(Path.GetDirectoryName(folder));
        _planned.Add(folder);
        Steps.Add(new PlannedStep(StepAction.CreateDirectory, folder));
    }
}
