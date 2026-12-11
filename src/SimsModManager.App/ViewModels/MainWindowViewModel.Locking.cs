using Microsoft.Extensions.Logging;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Lock and unlock in the shell. Locking changes no files, so it doesn't go through the journal and isn't in History:
/// it is saved, every view is updated in place (no reload), and the library shows a notice with Undo.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private LockSet _locks = LockSet.Empty;

    // Counts saved lock changes. A reload that read the locks before a newer change must not show its older copy
    // (and Organize must never plan with it): see ShowLibraryAsync and ReloadLocksAsync.
    private int _lockGeneration;

    private void SubscribeLocking()
    {
        Library.LockRequested += (_, request) => LastOperation = LockAsync(request);
        Details.LockRequested += (_, request) => LastOperation = LockAsync(request);
    }

    /// <summary>Saves <paramref name="request"/>, shows it everywhere, and offers Undo (unless this is the undo).</summary>
    internal async Task LockAsync(LockRequest request, bool offerUndo = true)
    {
        if (CurrentLibrary is not { } library)
        {
            return;
        }

        try
        {
            _lockGeneration++;
            var now = time.GetUtcNow().UtcDateTime;
            var ct = _lifetime.Token;
            string? notice = null;
            LockRequest? undo = null;
            switch (request.Action)
            {
                case LockAction.LockFiles:
                    var added = await lockRepository.LockFilesAsync(request.FileIds, now, ct);
                    if (added.Count > 0)
                    {
                        notice = added.Count == 1 ? "Locked 1 file. Organize won't move it." : $"Locked {added.Count:N0} files. Organize won't move them.";
                        undo = new LockRequest(LockAction.UnlockFiles, added);
                    }

                    break;
                case LockAction.UnlockFiles:
                    var removed = await lockRepository.UnlockFilesAsync(request.FileIds, ct);
                    if (removed.Count > 0)
                    {
                        notice = removed.Count == 1 ? "Unlocked 1 file." : $"Unlocked {removed.Count:N0} files.";
                        undo = new LockRequest(LockAction.LockFiles, removed);
                    }

                    break;
                case LockAction.LockFolder when request.Folder is { } folder:
                    if (await lockRepository.LockFolderAsync(library.Id, folder, now, ct))
                    {
                        notice = $"Locked “{folder}”. Organize won't move anything in it.";
                        undo = LockRequest.ForFolder(LockAction.UnlockFolder, folder);
                    }

                    break;
                case LockAction.UnlockFolder when request.Folder is { } folder:
                    if (await lockRepository.UnlockFolderAsync(library.Id, folder, ct))
                    {
                        notice = $"Unlocked “{folder}”.";
                        undo = LockRequest.ForFolder(LockAction.LockFolder, folder);
                    }

                    break;
            }

            await ReloadLocksAsync(library);
            if (offerUndo && notice is not null && undo is not null)
            {
                Library.ShowNotice(notice, () => LockAsync(undo, offerUndo: false));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Problem = $"The lock couldn't be saved: {e.Message}";
            LogLockFailed(logger, e);
        }
    }

    /// <summary>Reads the locks again and shows them in the library, sidebar and details pane.</summary>
    private async Task ReloadLocksAsync(LibraryInfo library)
    {
        var generation = _lockGeneration;
        var locks = await lockRepository.GetAsync(library.Id, _lifetime.Token);
        var missing = await MissingLockedFoldersAsync(library, locks);
        if (generation != _lockGeneration)
        {
            return; // another lock was saved meanwhile; its own reload shows the newer state
        }

        _locks = locks;
        Library.SetLocks(_locks, missing);
        Sidebar.UpdateCount(LibraryScope.Locked, Library.LockedCount);
        Details.RefreshLock();
    }

    // A few Directory.Exists calls, but they can hit a slow or sleeping disk: off the UI thread.
    private Task<IReadOnlyList<string>> MissingLockedFoldersAsync(LibraryInfo library, LockSet locks) =>
        locks.Folders.Count == 0
            ? Task.FromResult<IReadOnlyList<string>>([])
            : Task.Run(() => locks.MissingFolders(new GamePaths(library.RootPath)), _lifetime.Token);

    [LoggerMessage(Level = LogLevel.Error, Message = "Saving a lock failed")]
    private static partial void LogLockFailed(ILogger logger, Exception exception);
}
