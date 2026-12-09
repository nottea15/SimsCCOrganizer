namespace SimsModManager.Core.Operations;

/// <summary>
/// Checks a whole plan before anything is persisted or touched, so a batch that can't complete fails up front
/// instead of half-way. It walks the steps in order over a "virtual" file system (what will exist after each
/// step), so a plan that moves a file twice, or into a name an earlier step takes, is caught too.
/// </summary>
internal static class Preflight
{
    /// <summary>Spare room kept on a drive that receives copies, on top of the files themselves.</summary>
    internal const long SpaceMargin = 64L * 1024 * 1024;

    /// <summary>Short sentences for the user; empty when the plan can run.</summary>
    public static IReadOnlyList<string> Check(
        IReadOnlyList<PlannedStep> steps, JournalPaths paths, string trashRoot, Func<string, string, bool> sameVolume)
    {
        var reasons = new List<string>();
        var files = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); // path → exists, after the steps so far
        var copiedBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); // destination drive → bytes

        bool FileExists(string path) => files.TryGetValue(path, out var exists) ? exists : File.Exists(path);

        foreach (var step in steps)
        {
            string source;
            string? target;
            try
            {
                source = paths.Resolve(step.Source);
                target = paths.ResolveOptional(step.Target);
            }
            catch (InvalidOperationException e)
            {
                reasons.Add(e.Message);
                continue;
            }

            if (string.Equals(Path.GetFileName(source), "Resource.cfg", StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add("Resource.cfg tells the game how to load Mods; it is never moved.");
                continue;
            }

            if (step.Action is not (StepAction.Move or StepAction.Trash))
            {
                continue; // directory steps check themselves when they run, and never lose data
            }

            if (!FileExists(source))
            {
                reasons.Add($"\"{step.Source}\" is missing (moved or deleted since the last scan?). Rescan and try again.");
                continue;
            }

            if (target is not null && (FileExists(target) || Directory.Exists(target)))
            {
                reasons.Add($"\"{step.Target}\" already exists, and nothing is ever overwritten.");
                continue;
            }

            var destination = target ?? trashRoot;
            if (!sameVolume(source, destination))
            {
                var drive = Path.GetPathRoot(Path.GetFullPath(destination)) ?? destination;
                copiedBytes[drive] = copiedBytes.GetValueOrDefault(drive) + new FileInfo(source).Length;
            }

            files[source] = false;
            if (target is not null)
            {
                files[target] = true;
            }
        }

        foreach (var (drive, bytes) in copiedBytes)
        {
            if (FreeSpace(drive) is { } free && free < bytes + SpaceMargin)
            {
                reasons.Add($"Not enough free space on {drive}: {bytes / (1024 * 1024):N0} MB needed, {free / (1024 * 1024):N0} MB free.");
            }
        }

        return reasons;
    }

    private static long? FreeSpace(string drive)
    {
        try
        {
            return new DriveInfo(drive).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null; // a network share DriveInfo can't read: the copy itself will report a full disk
        }
    }
}
