using SimsModManager.Core.Files;

namespace SimsModManager.Core.Operations;

/// <summary>
/// Carries out one step on disk. This is the only code in the app that moves or removes anything in the user's
/// folders (CLAUDE.md rule 3; a grep for File.Move / Directory.Delete elsewhere is a review failure).
/// </summary>
/// <remarks>
/// Every step is idempotent: before acting, it checks whether its effect is already in place (the target exists
/// and the source doesn't), which is exactly the state a crash right after the change but before it was recorded
/// leaves behind. Paths here are absolute; <see cref="JournalPaths"/> resolved and checked them.
/// </remarks>
internal sealed class StepExecutor(Func<string, string, bool> sameVolume)
{
    /// <summary>
    /// Default volume test: same drive letter or UNC share, and no junction or symbolic link on the way. A move within
    /// one volume is an atomic rename. Behind a junction (Documents moved with mklink, say) the drive letter can lie:
    /// File.Move would then quietly copy and delete, and a crash half-way would leave a truncated file under the
    /// final name. When unsure, the answer is "no", and the slower verified copy is used.
    /// </summary>
    public static bool IsSameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase)
        && !HasLinkOnTheWay(a) && !HasLinkOnTheWay(b);

    private static bool HasLinkOnTheWay(string path)
    {
        for (var dir = Path.GetDirectoryName(path); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            var info = new DirectoryInfo(dir);
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// For a step that never completed, during a roll back: removes what an interrupted cross-volume move can leave
    /// at the target, while the source is still there. That is our own <c>.ccpartial</c> copy, or a complete copy
    /// identical to the source (the crash came after the rename). A different file at the target is left alone.
    /// </summary>
    public async Task DiscardIncompleteMoveAsync(string source, string target, CancellationToken ct)
    {
        var partial = target + PartialSuffix;
        if (File.Exists(partial))
        {
            File.Delete(partial);
        }

        if (File.Exists(source) && File.Exists(target) && !sameVolume(source, target)
            && await IsSameContentAsync(source, target, ct).ConfigureAwait(false))
        {
            File.Delete(target);
        }
    }

    private const string PartialSuffix = ".ccpartial";

    /// <summary>Returns <see cref="StepStatus.Done"/> if the step's change is now on disk, <see cref="StepStatus.Skipped"/>
    /// if there was nothing to do. Throws if it can't be done; then nothing changed.</summary>
    public async Task<StepStatus> ExecuteAsync(StepAction action, string source, string? target, CancellationToken ct)
    {
        switch (action)
        {
            case StepAction.Move or StepAction.Trash:
                await MoveFileAsync(source, target ?? throw new InvalidOperationException($"A {action} step needs a target."), ct).ConfigureAwait(false);
                return StepStatus.Done;

            case StepAction.CreateDirectory:
                if (Directory.Exists(source))
                {
                    return StepStatus.Skipped;
                }

                if (File.Exists(source))
                {
                    throw new IOException($"Can't create the folder \"{source}\": a file has that name.");
                }

                Directory.CreateDirectory(source);
                return StepStatus.Done;

            case StepAction.DeleteDirectoryIfEmpty:
                if (!Directory.Exists(source) || Directory.EnumerateFileSystemEntries(source).Any())
                {
                    return StepStatus.Skipped; // never removes anything that holds files
                }

                Directory.Delete(source, recursive: false);
                return StepStatus.Done;

            default:
                throw new InvalidOperationException($"Unknown step action {action}.");
        }
    }

    private async Task MoveFileAsync(string source, string target, CancellationToken ct)
    {
        var sourceExists = File.Exists(source);
        var targetExists = File.Exists(target);

        if (!sourceExists && targetExists)
        {
            return; // already done: a previous attempt moved it, then stopped before recording that
        }

        if (!sourceExists)
        {
            throw new FileNotFoundException($"\"{source}\" is missing.", source);
        }

        if (targetExists || Directory.Exists(target))
        {
            // Across volumes, a crash between "copy verified" and "source deleted" leaves both. If they're
            // identical, finishing the move is safe; anything else is someone else's file, which is never overwritten.
            if (targetExists && !sameVolume(source, target) && await IsSameContentAsync(source, target, ct).ConfigureAwait(false))
            {
                File.Delete(source);
                return;
            }

            throw new IOException($"\"{target}\" already exists; it was not overwritten.");
        }

        var folder = Path.GetDirectoryName(target);
        if (folder is not null)
        {
            Directory.CreateDirectory(folder); // normally there already (a CreateDirectory step, or the trash folder)
        }

        if (sameVolume(source, target))
        {
            File.Move(source, target, overwrite: false); // a rename: atomic, never half-done
            return;
        }

        await CopyVerifyDeleteAsync(source, target, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A move across volumes, made crash-safe: copy to a temporary name, verify size and hash, rename to the target,
    /// and only then delete the source. At every point at least one complete copy exists.
    /// </summary>
    private static async Task CopyVerifyDeleteAsync(string source, string target, CancellationToken ct)
    {
        var partial = target + PartialSuffix;
        if (File.Exists(partial))
        {
            File.Delete(partial); // our own leftover from an interrupted copy, never a user file
        }

        File.Copy(source, partial, overwrite: false);
        if (!await IsSameContentAsync(source, partial, ct).ConfigureAwait(false))
        {
            File.Delete(partial);
            throw new IOException($"Copying \"{source}\" to another drive produced a different file; the original was kept.");
        }

        File.Move(partial, target, overwrite: false);
        File.Delete(source);
    }

    private static async Task<bool> IsSameContentAsync(string a, string b, CancellationToken ct) =>
        new FileInfo(a).Length == new FileInfo(b).Length
        && await ContentHasher.HashFileAsync(a, ct).ConfigureAwait(false) == await ContentHasher.HashFileAsync(b, ct).ConfigureAwait(false);
}
