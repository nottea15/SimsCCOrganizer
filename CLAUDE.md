# CLAUDE.md: Sims 4 Mod Manager ("CC Organizer")

A Windows-first desktop app (C# / .NET 10 / Avalonia 12) that scans a The Sims 4 `Mods` folder. It classifies every file by reading its contents, detects creators, and safely reorganizes, disables, deduplicates and merges custom content (CC).

**Read before working:**
- `docs/TECHNICAL.md`: architecture, project layout, data model, threading.
- `docs/DEVELOPMENT_PLAN.md`: the phase you are working on and its "done when" criteria.
- `docs/RESEARCH_AND_PLAN.md`: domain background (how Sims 4 mods work) and product scope.
- `design/ui-mockup.html` and the Figma file: the UI the app must match.
- Project skills in `.claude/skills/`: `avalonia-ui`, `sims4-packages`, `safe-file-operations`. Load the relevant one before touching that area. `project-review` is the review checklist. `landing-page` keeps `site/` true to the app (a Stop hook in `.claude/settings.json` asks for it when app changes may affect the page).
- Subagent `.claude/agents/code-reviewer.md`: read-only reviewer that applies `project-review`.

The owner is an experienced developer who is **new to .NET and Avalonia**. See "Learning mode" below.

---

## 1. Hard rules (never break these)

### User data safety
1. **Never touch a real Sims 4 folder** (`Documents\Electronic Arts\The Sims 4\…`) during development, tests or debugging. Use `tests/fixtures/`, a temp directory, or the sandbox from `tools/SimsModManager.SandboxGen` (see DEVELOPMENT_PLAN Part A½). The dev machine has no game installed. Any code path that mutates files must accept the root path as a parameter. Never hard-code the Documents path outside `GamePaths`.
2. **Never hard-delete user files.**
   - "Delete" means moving the file to the app trash or the Recycle Bin.
   - Only an explicit user "Purge" action may delete permanently, and it needs its own confirmation.
3. **Every file mutation (move, rename, disable, merge, delete) goes through `OperationJournal`.**
   - No `File.Move` or `File.Delete` calls anywhere else in the codebase.
   - The one exception: `Core/Backups/ModsBackup` renames or deletes its own unfinished `Mods backup ….zip.partial`, only inside the app's backups folder (path-checked). It never touches the game folder.
   - Plan the batch → write it to the journal → execute → mark done.
   - Every batch must be undoable.
4. **Never mutate files while the game is running.** Check `GameProcessWatcher` (`TS4_x64.exe`) before any batch, and refuse with a clear message.
5. **Treat mod files as untrusted input.**
   - `.ts4script` files are ZIPs of Python bytecode: list their entries, never extract them to disk and never execute them.
   - Parsers must survive truncated or corrupt `.package` files: catch the error, mark the file `Corrupt`, and continue the scan.
   - Never let one bad file abort a scan.
6. **Do not commit real CC files** (they are other creators' copyrighted work and are large).
   - Committed tests use **synthetic** packages built in test code.
   - Real samples go in `tests/fixtures/private/`, which is git-ignored.
7. **The organize rules are invariants.** A folder plan that breaks any of them is a bug:
   - `.ts4script` files at most 1 folder below `Mods`.
   - A `.ts4script` and its same-named `.package` stay in the same folder.
   - `.package` depth stays within the limit set in `Resource.cfg` (default 5).
   - Tray files go to `Tray\`.
   - `Resource.cfg` is never moved.

### Architecture
8. **`SimsModManager.Core` must not reference Avalonia** or any UI package. All domain logic, IO, parsing and the DB live in Core and are tested there.
9. **MVVM strictly.**
   - Views (`.axaml` + code-behind) contain no business logic. Code-behind is allowed only for purely visual concerns (focus, animations, scroll position).
   - ViewModels never reference `Control`s, `Window`s or other view types.
   - Dialogs and navigation go through services (`IDialogService`, `INavigationService`).
10. **Compiled bindings everywhere.** Every view and every `DataTemplate` declares `x:DataType`. Reflection bindings are not allowed.
11. **Dependency injection** through `Microsoft.Extensions.DependencyInjection`. No service locators in ViewModels, and no static mutable state (`static` is fine only for pure functions and constants).
12. **Sims 4 resource type IDs live in one file**: `Core/Packages/ResourceTypes.cs`. Never put magic hex numbers anywhere else.

### Async & threading
13. **Never block the UI thread.** No `.Result`, `.Wait()` or `.GetAwaiter().GetResult()` on tasks. Async all the way down.
14. Long operations (scan, organize, merge, hashing) take a `CancellationToken`, report through `IProgress<T>`, and run off the UI thread.
15. Only ViewModels touch UI-bound state. Results from background work are marshalled with `Dispatcher.UIThread.Post` or `InvokeAsync`, or by awaiting from the UI context.
16. Dispose what you open: `FileStream`, `DataBasePackedFile`, `Bitmap`, `SqliteConnection`. Use `using` / `await using`.
16a. In **Core**, every `await` uses `.ConfigureAwait(false)`: library code shouldn't hop back onto the caller's (UI) thread. In **App** code, don't use it, because ViewModels must resume on the UI thread.

### Code quality
17. `Nullable` is enabled and **warnings are errors** (set in `Directory.Build.props`). Don't add `!` or `#pragma warning disable` to silence the compiler; fix the cause. If a suppression is truly needed, add a one-line comment explaining why.
18. C# conventions:
    - File-scoped namespaces, one public type per file, file name = type name.
    - `record` / `record struct` for immutable data.
    - `sealed` by default.
    - `PascalCase` for types and members, `_camelCase` for private fields, `Async` suffix on async methods.
19. Follow `.editorconfig`. Run `dotnet format` before finishing.
20. **NuGet packages are added only through `Directory.Packages.props`** (central package management), with no versions in `.csproj` files.
    - **Ask the user before adding any new package.**
    - No packages with commercial or non-OSS licenses (e.g. FluentAssertions ≥ 8, MediatR ≥ 13, AutoMapper ≥ 15).
21. Logging through `ILogger<T>`, never `Console.WriteLine` in app code. Never log full file contents. Paths are OK.

### Testing & "done"
22. Every Core change comes with xUnit tests. Bug fix = a failing test first, then the fix.
23. A task is **done only when** `dotnet build` passes with 0 warnings and `dotnet test` passes. Never delete, skip or weaken a test to get green. If a test is wrong, say so and explain why.
24. UI changes: run the app and check the change visually against `design/ui-mockup.html`. Use Avalonia.Headless tests for ViewModel↔View wiring where practical.

### Process
25. Work in the order of `docs/DEVELOPMENT_PLAN.md`. Don't start features from later phases, and don't add features that aren't in the docs without asking.
26. Small, reviewable changes. Each change keeps the solution building.
27. Don't run `git commit` / `push` unless the user asks.
27a. Before committing a finished phase or any change that touches file operations, run the `code-reviewer` subagent on it and fix its blockers first.
28. When behavior, architecture or the schema changes, update `docs/TECHNICAL.md` in the same change.
29. The DB schema changes only through a new numbered migration (`Core/Data/Migrations/NNNN_Name.sql`). Never edit an applied migration.

---

## 2. Learning mode (owner is learning .NET + Avalonia)
- When you introduce a .NET or Avalonia concept for the first time (e.g. source generators, `IAsyncEnumerable`, compiled bindings, styles/selectors, DI lifetimes), end your summary with a short **"Concept:"** note. Two to five sentences: what it is, why it's used here, and the closest equivalent in mainstream web or backend development.
- Prefer idiomatic, boring .NET over clever code. The code is also teaching material.
- Comment *why*, not *what*.

---

## 3. Commands
```powershell
dotnet build                                   # build everything (must be 0 warnings)
dotnet test                                    # run all tests
dotnet run --project src/SimsModManager.App    # run the desktop app
dotnet run --project tools/SimsModManager.ScanCli -- scan "D:\path\to\Mods-copy"   # headless scan report
dotnet run --project tools/SimsModManager.ScanCli -- scan "D:\SimsSandbox\The Sims 4" --db "D:\SimsSandbox\index.db"   # incremental, into a SQLite index
dotnet run --project tools/SimsModManager.SandboxGen -- reset D:\SimsSandbox   # (re)create the fake Sims 4 folder
dotnet format                                  # apply .editorconfig style
```

## 4. Layout (summary; full version in docs/TECHNICAL.md)
```
SimsModManager.slnx
Directory.Build.props / Directory.Packages.props / .editorconfig
src/SimsModManager.Core/     domain, scanning, classification, operations, data (NO UI)
src/SimsModManager.App/      Avalonia app: Views, ViewModels, Services, Styles
tools/SimsModManager.ScanCli console front-end for Core (debugging/scans)
tools/SimsModManager.SandboxGen creates/resets a fake Sims 4 folder for manual testing
tests/SimsModManager.TestKit synthetic packages/scripts/temp dirs, shared by tests and SandboxGen
tests/SimsModManager.Core.Tests/   xUnit
tests/SimsModManager.App.Tests/    xUnit + Avalonia.Headless
docs/  design/  .claude/skills/
```

## 5. Domain cheat-sheet
- `.package` = DBPF archive of resources keyed by TGI (Type, Group, Instance). We classify files from the resource **index**, which is cheap to read. Read resource bodies only on demand.
- `.ts4script` = ZIP of Python bytecode. Max 1 folder deep.
- Tray files (`.trayitem`, `.blueprint`, `.bpi`, `.householdbinary`, `.hhi`, `.sgi`, `.room`, `.rmi`) belong in `Tray\`.
- After changing mods, offer to delete `localthumbcache.package`.
- Details: `.claude/skills/sims4-packages/SKILL.md`.
