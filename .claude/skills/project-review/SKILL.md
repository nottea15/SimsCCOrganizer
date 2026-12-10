---
name: project-review
description: Use when reviewing code changes in this repo (a diff, a commit, a branch, staged changes, or a phase before committing) — the project-specific review checklist for the Sims 4 Mod Manager (C#/.NET 10/Avalonia 12): user-data safety, architecture boundaries, async/threading, Sims 4 domain invariants, tests and docs. Also defines the review report format. The code-reviewer subagent follows this skill.
---

# Project code review

Review against **CLAUDE.md** (the rules are the spec). A finding must point to a concrete line and a concrete consequence. Don't report style that `dotnet format` already enforces, and don't speculate.

## 1. Establish the scope
Pick the narrowest that matches the request:
- Uncommitted work: `git status --short` + `git diff` + `git diff --staged` (include untracked files: read them).
- Last commit: `git show --stat HEAD` then `git show HEAD`.
- A range or branch: `git diff <base>...HEAD`.

List the files in scope before reviewing. Read each changed file **in full**, not just the hunks: most bugs here are about context (which thread, which project, which folder).

## 2. Mechanical gates (run them, report the results verbatim)
```powershell
dotnet build -nologo -v q
dotnet test --no-build -nologo
dotnet format --verify-no-changes -v q
```
Any warning, test failure or format diff is a **Blocker**. If a command can't run, say so; never assume it passes.

## 3. Grep checks (each hit gets reviewed, not auto-reported)
| Search (regex) | Where | Problem if found |
|---|---|---|
| `File\.(Move\|Delete\|Copy\|Replace\|WriteAll)\|Directory\.(Delete\|Move)` | `src/` outside `Operations/` | File mutation bypassing `OperationJournal` (rule 3). Reads/temp files in Core are OK: check intent. The one allowed exception is `Core/Backups/ModsBackup` on its own `.zip.partial` (path-checked by `OwnFile`). Note: ripgrep honours `.gitignore`; search with `--no-ignore` so an ignored folder can't hide a hit. |
| `Electronic Arts` | `src/`, `tests/`, `tools/` (outside `GamePaths` and the SandboxGen guard) | Hard-coded real game path (rule 1) |
| `\.Result\b\|\.Wait\(\)\|GetAwaiter\(\)\.GetResult` | everywhere | Blocking on async (rule 13) |
| `async void` | everywhere except event handlers | Unobservable exceptions |
| `using Avalonia\|Avalonia\.` | `src/SimsModManager.Core/` | Core must not reference UI (rule 8) |
| `0x[0-9A-Fa-f]{8}` | `src/` outside `Packages/ResourceTypes.cs` | Magic resource type IDs (rule 12) |
| `await [^;]*;` lacking `ConfigureAwait(false)` | `src/SimsModManager.Core/` | Rule 16a |
| `ConfigureAwait\(false\)` | `src/SimsModManager.App/` | ViewModel continuation may leave the UI thread |
| `x:DataType` missing in an `.axaml` root or `DataTemplate` | `src/SimsModManager.App/` | Reflection bindings (rule 10) |
| `#pragma warning disable\|SuppressMessage\|!;\|!\.` | everywhere | Silenced compiler/analyzer; needs a justification comment (rule 17) |
| `PackageReference Include=".*" Version=` | `*.csproj` | Version outside central management (rule 20) |
| `Process\.Start\|ZipFile\.ExtractToDirectory\|ExtractToFile` | everywhere | Executing or extracting mod content (rule 5) |
| `catch \(Exception` without `when` / rethrow | everywhere | Swallowing cancellation or real errors |

## 4. Judgment checklist
**Safety (highest priority)**
- Can any code path modify, move or delete a user file without going through the journal, a pre-flight check, and the game-running check?
- Would a crash halfway leave the user's folder in an unrecoverable state?
- Do organize/move plans still respect the invariants (script ≤1 deep, script+package together, Resource.cfg depth, tray → Tray, Resource.cfg never moved)?
- Do parsers of untrusted files fail safely on truncated, huge or garbage input (bounds checks, size limits, no unbounded allocation)?

**Correctness**
- Off-by-one in depth and path math (`Path.GetRelativePath`, separators, trailing slashes, case-insensitive comparisons on Windows).
- Concurrency: shared mutable state in `Parallel.ForEachAsync` and progress callbacks; `Interlocked`/`Lock` used where needed; channels completed on every path (including exceptions).
- Cancellation: tokens passed all the way down; `OperationCanceledException` not swallowed or turned into "corrupt file".
- Disposal: `await using` for packages and streams; bitmaps evicted from caches get disposed.
- Nullability: no `!` that a real file could make wrong.

**Architecture & conventions**
- Right project? (domain/IO → Core; views/VMs → App; test helpers → TestKit.)
- Pure logic stays pure (`Classifier`, `BodyTypes`, `PlanValidator`): no IO.
- Records for immutable data, `sealed` by default, one public type per file (small companion enums/records next to their owner are OK).
- No new NuGet package without the owner's approval (rule 20).

**Tests**
- New behavior has tests; bug fixes have a regression test.
- Tests use `TempDirectory` and TestKit builders, never a real folder, no sleeps or timing assumptions, deterministic randomness (`new Random(seed)`).
- Assertions check the behavior, not the implementation details.

**Docs (rule 28)**
- Behavior, schema or architecture changed → `docs/TECHNICAL.md` updated. New domain fact → the relevant skill updated.

## 5. Severity
- **Blocker**: data loss/corruption risk, rule-1/2/3/5 violation, build/test/format failure, crash on realistic input.
- **Major**: wrong results, threading/cancellation bug, architecture-rule violation, missing tests for new logic.
- **Minor**: edge case unlikely in practice, unclear naming, missing doc update.
- **Nit**: optional polish. Keep these few.

## 6. Report format
```
## Review: <scope>
Gates: build ✅/❌ · tests ✅ N passed/❌ · format ✅/❌

### Blockers
1. path/File.cs:123: <what is wrong>. <concrete consequence / failing scenario>. Fix: <specific change>.
### Major
…
### Minor / Nits
…
### Looks good
- <1–3 bullets of things done well or explicitly verified, e.g. "checked: no file mutation outside the journal">
```
- Order by severity, then by file.
- If there are no findings in a section, omit the section. If there are no findings at all, say so plainly. Never invent findings to fill space.
- The review never edits files. Fixes are proposed; the main agent or the owner applies them.
