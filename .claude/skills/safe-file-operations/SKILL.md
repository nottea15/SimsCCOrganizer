---
name: safe-file-operations
description: Use before writing any code that moves, renames, disables, trashes, merges, unmerges or otherwise changes files in a user's Sims 4 folder — the OperationJournal pattern, undo, crash recovery, path handling, and the organize-plan invariants.
---

# Safe file operations

The app reorganizes tens of GB of someone's collected CC. A bug here destroys hours of the user's work, so these patterns are mandatory.

## The only allowed flow
```
Plan (pure) → Validate (PlanValidator) → Preview (UI) → Journal.Persist(batch, Planned)
→ check game not running → Execute steps (mark each Done) → batch Done
```
- `File.Move`, `File.Delete`, `Directory.Delete` and `File.WriteAll*` on user paths appear **only** inside `OperationJournal` step executors. A grep for them elsewhere in Core is a review failure.
- There are no "quick" moves outside the journal, not even for a single file.

## Steps
| Action | Inverse |
|---|---|
| `Move(from, to)` | `Move(to, from)` |
| `CreateDirectory(path)` | `DeleteDirectoryIfEmpty(path)` |
| `Trash(path)` → moved to `%LocalAppData%\SimsModManager\trash\<opId>\<relpath>` | `Move` it back |
| `WriteNewFile(path, tempSource)` (merge output) | `Trash(path)` |
| `DeleteDirectoryIfEmpty(path)` | `CreateDirectory(path)` |

There is no "Delete" step. Permanent deletion is a separate, explicit **Purge Trash** feature with its own confirmation.

## Rules
1. **Persist before acting.** Write the batch and all its steps in one DB transaction, then start executing.
2. **Mark each step Done right after it succeeds** (its own small transaction). On an exception, mark the step Failed and stop. Offer **Roll back** (inverse of the Done steps, in reverse order) or **Retry**.
3. **Crash recovery:** at startup, any batch in `Running` or `RollingBack` → show the recovery dialog (Resume / Roll back; a crashed rollback can only be continued). Steps found already effectively done on resume are marked `Skipped`. Before executing a step, check whether it is already effectively done (the target exists and the source doesn't). This makes steps idempotent.
4. **Pre-flight checks** (fail the whole batch before touching anything):
   - the game is not running
   - every source exists, and no target exists unless a collision rule covers it
   - free disk space (merge and backup)
   - all paths are under the configured Sims 4 root (no path traversal: normalize with `Path.GetFullPath` and check the prefix)
5. **Same volume:** moves within one volume are renames (atomic). If the trash or disabled folder is on another volume, copy, verify the size and hash, then delete the source. Do this only inside the step executor.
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
