using SimsModManager.Core.Game;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// What the planner and validator may ask the disk, for root-relative paths: is there a file, is there a folder.
/// Tests answer from a pretend folder; the app from the real one.
/// </summary>
internal sealed record PlanDisk(Func<string, bool> FileExists, Func<string, bool> DirectoryExists)
{
    public static PlanDisk For(GamePaths paths) => new(
        p => File.Exists(Path.Combine(paths.Root, p)),
        p => Directory.Exists(Path.Combine(paths.Root, p)));
}
