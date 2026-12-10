---
name: safe-file-operations
description: Use before writing any code that moves, renames, disables, trashes, merges, unmerges or otherwise changes files in a user's Sims 4 folder — the OperationJournal pattern, undo, crash recovery, path handling, and the organize-plan invariants.
---

# Safe file operations

The app reorganizes tens of GB of someone's collected CC. A bug here destroys hours of the user's work, so these patterns are mandatory.

## The only allowed flow
```
Plan (OperationPlanner / OrganizePlanner) → Validate (PlanValidator) → Preview (UI)
→ OperationJournal.RunAsync: game not running → Preflight → persist batch + steps as Running → execute (record each) → batch Done
```
- `File.Move`, `File.Delete`, `Directory.Delete` and `File.WriteAll*` on user paths appear **only** in `Core/Operations/StepExecutor`. A grep for them elsewhere in Core is a review failure.
  - The one owner-approved exception (CLAUDE.md rule 3): `Core/Backups/ModsBackup` renames and deletes its own `Mods backup ….zip.partial`, only directly inside the app's backups folder (checked by `OwnFile`), never in the game folder. Any other hit is still a failure.
- There are no "quick" moves outside the journal, not even for a single file.

## Steps
| Action | Inverse |
|---|---|
| `Move(from, to)` | `Move(to, from)` |
| `CreateDirectory(path)` | `DeleteDirectoryIfEmpty(path)` |
| `Trash(path)` → moved to `%LocalAppData%\SimsModManager\trash\<opId>-<time>\<relpath>` (target set when persisting) | `Move` it back |
| `WriteNewFile(path, tempSource)` (merge output, Phase 8; not implemented yet) | `Trash(path)` |
| `DeleteDirectoryIfEmpty(path)` | `CreateDirectory(path)` |

There is no "Delete" step. Permanent deletion is a separate, explicit **Purge Trash** feature with its own confirmation.

## Rules
1. **Persist before acting.** Write the batch and all its steps in one DB transaction (already `Running`: there is no "planned but not started" state), then start executing.
2. **Mark each step Done right after it succeeds** (its own small transaction, which also updates the `files` index row through `IndexSync`). On an exception, mark the step Failed and stop. Offer **Roll back** (inverse of the Done steps, in reverse order) or **Retry**.
3. **Crash recovery:** at startup, any batch in `Running`, `Failed` or `RollingBack` → show the recovery banner (Resume or Retry / Roll back / Keep as it is; a crashed rollback can only be continued). Before executing a step, check whether it is already effectively done (the target exists and the source doesn't). This makes steps idempotent. A move found already done is recorded **`Done`, not `Skipped`**: it happened (pre-flight proved the source existed and the target didn't), so a roll back or undo must reverse it. `Skipped` means "had nothing to do" (folder already there, folder not empty) and is never reversed. Roll back first records such unrecorded moves, then reverses the `Done` steps.
4. **Pre-flight checks** (fail the whole batch before touching anything):
   - the game is not running
   - every source exists, and no target exists unless a collision rule covers it
   - free disk space (merge and backup)
   - all paths are under the configured Sims 4 root (no path traversal: normalize with `Path.GetFullPath` and check the prefix)
5. **Same volume:** moves within one volume are renames (atomic). If the trash or disabled folder is on another volume, copy to `<target>.ccpartial`, verify the size and hash, rename to the target, then delete the source. If both copies exist and match (a crash after the rename), finishing means deleting the source, and rolling back means deleting the target copy. Treat a path behind a junction or symlink as another volume. Do this only inside the step executor.
5a. **One writer:** one batch at a time per app *and* across app instances (the journal lock file). No new batch while another waits for a Resume / Roll back decision.
6. **Collisions:** never overwrite. Append ` (2)`, ` (3)`, … before the extension **while planning**, so the final name is already in the persisted step. Never pick a name at execution time: a crash before recording it would make recovery mistake the pre-existing colliding file for the moved one.
7. **Paths:**
   - Store paths relative to the Sims 4 root in the DB, and resolve them at execution time.
   - Support long paths (> 260 characters; .NET handles this on Windows 10+ when the system policy allows it, so test it).
   - Sanitize generated folder names: strip `<>:"/\|?*`, trailing dots and spaces, and reserved names (`CON`, `NUL`, …).
8. **Organize invariants** (enforced by `PlanValidator`; any violation is an error and the plan is not executable):
   - `.ts4script` ≤ 1 folder deep under `Mods`
   - a script and its same-name `.package` stay together
   - `.package` depth ≤ the `Resource.cfg` limit
   - tray files → `Tray\`
   - `Resource.cfg` never moves
   - nothing leaves the Sims 4 root except to the app trash or the archive
9. **After a successful batch** that touched `Mods`, offer to delete `localthumbcache.package` (through a `Trash` step).
10. **Tests:** every step type has tests for execute, inverse, idempotent re-execute, and crash-in-the-middle recovery. Use a temp directory and never real folders.
