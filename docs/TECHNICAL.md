# Technical Description

*Status: Phases 0–4 implemented (skeleton, scanner/classifier, SQLite index, app shell with first-run scan); later sections describe the target architecture. Keep this file in sync with the code (CLAUDE.md rule 28).*

## 1. Stack

| Concern | Choice | Why |
|---|---|---|
| Runtime | **.NET 10 (LTS)**, C# 14 | Long-term support until late 2028; current language features. .NET 11 (the Avalonia template default) is a short-term release, so we deliberately stay on 10. |
| UI | **Avalonia 12.2.x** + Fluent2 theme (`Avalonia.Themes.Fluent2`) | Cross-platform XAML UI (Windows now, macOS possible later); WPF-like model, CSS-like styling |
| MVVM | **CommunityToolkit.Mvvm** | Source generators remove `INotifyPropertyChanged` boilerplate; Microsoft-maintained, MIT |
| DI / logging | **Microsoft.Extensions.DependencyInjection** + **Microsoft.Extensions.Logging** (10.0.x), Serilog file sink (`Serilog.Extensions.Logging` 10.x, `Serilog.Sinks.File`). Core only references `Logging.Abstractions`. No Generic Host: a desktop app doesn't need it | The standard .NET plumbing |
| Sims 4 packages | **LlamaLogic.Packages** | Reads and writes DBPF with Maxis compression; lazy resource loading |
| Database | **SQLite** via Microsoft.Data.Sqlite 10.0.x + **Dapper** 2.1.x | A local index of 10k–100k files; explicit SQL is easier to reason about and faster for bulk inserts than an ORM |
| Hashing | **System.IO.Hashing** (XxHash3/XxHash128) | Very fast non-crypto hash for duplicate detection |
| Tests | **xUnit** 2, **Avalonia.Headless** (driven through `HeadlessUnitTestSession`; `Avalonia.Headless.XUnit` requires xUnit v3), **NSubstitute** | Unit and headless UI tests |
| Packaging | `dotnet publish` (self-contained, win-x64) + **Velopack** | Installer and auto-update from GitHub Releases |

Versions are pinned in `Directory.Packages.props`. Check the latest stable versions when you scaffold. Avalonia 12 is recent, so prefer the official v12 docs over older blog posts written for v11.

## 2. Solution layout

```
SimsModManager.slnx                  ← solution file (new XML format, default in .NET 10)
Directory.Build.props                ← shared MSBuild settings for every project
Directory.Packages.props             ← central NuGet versions
.editorconfig                        ← code style, enforced in build
src/
  SimsModManager.Core/
    Game/            GamePaths, GameProcessWatcher, GameVersionReader, ResourceCfg
    Files/           FileKind, ModFile (record), FileScanner, Hashing, ZoneIdentifierReader
    Packages/        ResourceTypes, PackageInspector, PackageSummary, CasPartReader, ObjectCatalogReader, PackageDetailsReader, ImageFormat
    Creators/        CreatorGuess, CreatorGuesser (file-name guess until Phase 7)
    Thumbnails/      ThumbnailStore (disk cache of extracted thumbnails)
    Scripts/         ScriptInspector (.ts4script ZIP listing)
    Classification/  Category, Classifier, CreatorDetector, CreatorRule, Confidence
    Organizing/      FolderTemplate, OrganizePlanner, PlanValidator (invariants), MovePlan
    Operations/      OperationJournal (run/resume/roll back/undo), OperationPlanner (disable, enable, trash, undo, thumbnail cache),
                     StepExecutor (the only code that moves files), Preflight, JournalPaths, PlannedStep/OperationPlan, OperationRecord/JournalStep, enums
    Merging/         Merger, MergeManifest, Unmerger
    Data/            Database, Migrations (+ Migrations/*.sql embedded), LibraryRepository, FileRepository, OperationRepository,
                     IndexSync (keeps file rows in step with journal moves), query records
    Scanning/        ModScanner (pipeline), LibraryIndexer (incremental scan into the DB), ModFile, ScanResult
  SimsModManager.App/
    Program.cs, App.axaml(.cs)       ← entry point, theme, builds the DI container, start-up/exit wiring
    AppServices.cs                   ← DI registrations (AddCcOrganizer), shared with tests
    Views/           MainWindow, FirstRunView, ScanProgressView, SidebarView, LibraryView, DetailsView, HistoryView; later OrganizeWizard/…, Dialogs/…
    ViewModels/      MainWindowViewModel (shell; file operations in MainWindowViewModel.Operations.cs), HistoryViewModel (+ HistoryEntry),
                     FileActionRequest, FirstRunViewModel, ScanProgressViewModel, SidebarViewModel (+ NavEntry),
                     LibraryViewModel (+ LibraryItem, LibraryQuery, LibraryScope, LibraryRow, CardViewModel), DetailsViewModel,
                     Labels, CategoryStyle, GameState, Formatting
    Services/        IDialogService/DialogService, ISystemShell/SystemShell (Explorer, clipboard), IThumbnailCache/ThumbnailCache
                     (+ ThumbnailLease), AppLogging (Serilog file)
    Styles/          Tokens.axaml (colors, radii, spacing from the Figma), Templates.axaml (shared data templates), Controls/*.axaml
    Converters/      TextConverters
    ViewLocator.cs
tools/
  SimsModManager.ScanCli/            ← console app: scan a folder and print a report; `details` prints names, creator guesses and thumbnails
  SimsModManager.SandboxGen/         ← creates/resets a fake, messy "The Sims 4" folder (marker file guards deletes)
tests/
  SimsModManager.TestKit/            ← PackageBuilder, CasPartWriter, ScriptBuilder, TempDirectory (shared by tests + SandboxGen)
  SimsModManager.Core.Tests/
  SimsModManager.App.Tests/
```

**The dependency rule:** `App → Core`, `ScanCli → Core`, `Tests → (Core | App)`. Core depends on nothing project-local and has no UI packages.

## 3. Core components

### 3.1 Scanning pipeline
`Scanning/ModScanner.ScanAsync(GamePaths, ScanOptions, IProgress<ScanProgress>, ct)` → `ScanResult` (files, duplicate groups, TGI conflicts, skipped paths). It covers `Mods` and, if it exists, `Mods_Disabled` (Phase 6): a file there is `ModFile.Disabled`, its path is relative to `Mods_Disabled`, and it gets no placement problems (the game doesn't load it) and takes no part in TGI conflicts. Duplicates include disabled copies (they still take space). Per file: `ContentHasher` (XxHash128), `PackageInspector` / `ScriptInspector`, `Classifier`, plus placement checks into `FileProblems`. `Scanning/LibraryIndexer.IndexAsync` wraps it for incremental scans into the DB (§3.8).
```
producer task ──► [bounded Channel<FileInfo>] ──► Parallel.ForEachAsync (N inspectors) ──► results ──► LibraryIndexer: batched writes
 (enumerate)                                       (ShouldInspect filter, hash,                         (single writer, after the scan)
                                                    PackageInspector, ScriptInspector, Classifier)
```
- **Incremental:** `ScanOptions.ShouldInspect` lets `LibraryIndexer` skip files whose `(size, last-write ticks)` match the index. A file is re-inspected anyway if it was Unreadable last time, or has no hash yet. Files that disappeared are soft-removed (`removed_utc`). A changed Resource.cfg depth or a bumped `LibraryIndexer.IndexVersion` forces a full re-inspection. Measured on SandboxGen libraries: 3,029 files: first scan 1.5 s, unchanged rescan 0.2 s; 100,029 files: first scan 68 s, unchanged rescan 5.4 s, all report queries ~2.5 s, DB 61 MB. (Synthetic packages hold ~6 resources each; real CC holds more, so expect a slower first scan and a bigger `resources` table.)
- **Parallelism:** `System.Threading.Channels` with bounded capacity, so a slow disk doesn't fill memory. Inspectors run at `Environment.ProcessorCount` parallelism. There is a single DB writer, because SQLite has one writer at a time. Nothing is written until the scan completes, so a cancelled scan can't mark unvisited files as removed.
- **Errors:** a per-file try/catch records the innermost exception message in `ModFile.Error` and sets `FileProblems.Corrupt` (truncated or not a real Sims 4 file) or `FileProblems.Unreadable` (locked by another program or access denied: the file may be fine, so it is never offered for clean-up). Cancellation is never turned into either. A locked `Resource.cfg` falls back to depth 5. The scan never aborts on a bad file. `LibraryIndexer` takes an optional `ILogger<LibraryIndexer>` and logs one summary line per scan (via a `[LoggerMessage]` source-generated method).
- **Untrusted sizes:** resource sizes come from the package's own index, so `PackageInspector` skips CASP bodies larger than `MaxCasPartBytes` (1 MiB) instead of letting a corrupt index trigger a multi-GB allocation.
- **Duplicates / conflicts:** duplicates group by `(XxHash128, size)`. A TGI conflict is the same resource key in two or more loaded packages whose contents differ. Too-deep packages are excluded, and so are the types in `ResourceTypes.IgnoredForConflicts`: string tables, and tool metadata the game never reads (Sims 4 Studio's `S4sMergedPackageManifest`, which every merged package carries under the same key; real CC showed 11 unrelated packages "conflicting" on it). With `ComputeHashes = false` every other shared key counts.
- **Progress:** `IProgress<ScanProgress>` (files found, inspected, current path). **Cancellation:** a `CancellationToken` checked between files.

### 3.2 Package inspection
- `PackageInspector.InspectAsync(path)` opens the DBPF with LlamaLogic and reads **only the index** into a `PackageSummary`. The summary holds counts per resource type and a list of TGI keys for conflict detection.
- Resource bodies are read **on demand**: the CASP body type by `CasPartReader` while classifying; the in-game name and the thumbnail by `PackageDetailsReader` when the UI needs them.
- **`PackageDetailsReader`** (static; throws on corrupt files, callers catch):
  - `ReadTitleAsync`: the name key of the first CAS part (`CasPartReader.TryReadTitleKey`) or catalog object (`ObjectCatalogReader.TryReadNameKey`, a uint32 at offset 8), looked up in the package's string tables, English first (the STBL locale is the top byte of its instance). Measured on real CC: Build/Buy items usually have names; most CAS parts have title key 0 or no string table, so cards show the cleaned file name and only the details pane shows the in-game name.
  - `ReadThumbnailAsync`: prefers the thumbnail sharing the first item's instance, then the largest; PNGs are returned as is, Sims 4 translucent JPEGs are converted to PNG (falling back to the raw JPEG). Bodies over `MaxResourceBytes` (4 MiB, untrusted index sizes) are skipped.
- All type IDs come from `ResourceTypes.cs`, which takes them from LlamaLogic's `ResourceType` enum (so they match the library that reads the files). Still to verify on real CC: the CASP body-type layout in `CasPartReader` and the `BodyTypes` → subcategory map.

### 3.3 Classification
`Classifier` is a pure function: `Classify(FileKind, PackageSummary?) → FileClassification(Category, CasSubcategory?, ClassificationHints)`. The CAS subcategory comes from the most common body type in `PackageSummary.BodyTypeCounts` (filled by `CasPartReader`).

- **Categories (Phase 2):** `CreateASim` (subcategories Hair, Hat, Top, Bottom, FullBody, Shoes, Accessory, FacialHair, Makeup, Eyebrows, Eyes, SkinDetail, Tattoo, Other), `BuildBuy`, `ScriptMod`, `Tuning`, `PoseAnimation`, `TrayItem`, `Archive`, `Config`, `Junk`, `Corrupt`, `Unknown`. Build/Buy subcategories and `DefaultReplacement` come later.
- **Hints:** `Mixed` (e.g. CAS + gameplay tuning in one package) and `Empty` (a package with no resources).
- **Rules, in order:** CAS parts at least as many as objects → CreateASim; else objects → BuildBuy; else animation clips → PoseAnimation; else tuning/SimData → Tuning; else Unknown.
- Being pure, it is easy to unit-test with synthetic summaries.

### 3.4 Creator detection
`CreatorDetector` combines scored signals into `(Creator?, Confidence, Evidence[])`:

1. **The `Zone.Identifier` NTFS stream.** Read `HostUrl` / `ReferrerUrl` → the source domain (patreon, thesimsresource, tumblr, curseforge…) and a creator name parsed from the URL path.
2. **Filename patterns.** `[Creator] x`, `Creator_x`, `Creator-x`, and known prefixes.
3. **Current parent folder name.**
4. **Package hints.** Tuning instance names `creator:…`; STBL strings.
5. **Zip-sibling grouping.** Files extracted together (same zone URL or the same mtime cluster).
6. **User rules.** Prefix, regex or domain → creator. These have the highest priority.

A result below the threshold (default 0.5) goes to `Unknown`. Every result keeps its evidence list, so the UI can show "detected from: filename, patreon.com URL".

**Until Phase 7:** `Creators/CreatorGuesser.Guess(relativePath)` is a pure, file-name-only stand-in (signal 2) so the library can group by creator. It takes a leading `[Tag]`/`(Tag)` or a `Prefix_`/`Prefix-`, and rejects implausible names (3–32 chars, at least one letter, not a version number, not in a stoplist of generic words like `hair`, `cc`, `ts4`). The UI labels these groups "guessed from file names". Nothing is stored; Phase 7 replaces it with `CreatorDetector` and the `creators` table.

### 3.5 Organizing
- `OrganizePlanner` takes the files, a `FolderTemplate` (e.g. `{Category}/{Creator}`) and options, and returns a `MovePlan` (a list of from→to moves).
- `PlanValidator` enforces the CLAUDE.md invariants (script depth, script+package pairing, max depth, tray routing, `Resource.cfg`, name collisions → `" (2)"` suffix). The planner output is **always** validated before it is shown or executed.
- The UI renders the `MovePlan` as a before/after tree. Executing it means `OperationJournal.ExecuteAsync(plan)`.

### 3.6 Operation journal (safety core)
```
operations(id, library_id, kind, description, status, undo_of, created_utc, started_utc, finished_utc)
operation_steps(id, operation_id, seq, action, source_path, target_path, status, error, done_utc)
```
Schema in `0001_Init.sql`; values are C# enums stored by name (validated in C#, not CHECK lists, so new values never need a table rebuild). Everything lives in `Core/Operations`; the flow is a write-ahead journal, the same idea as a database's WAL:

```
OperationPlanner (decides every path) → OperationJournal.RunAsync: game check → Preflight → persist batch + all steps (one transaction)
  → for each step: StepExecutor (disk) → OperationRepository.MarkStepAsync (step status + IndexSync, one transaction) → batch Done
```
- **Steps** (`StepAction`): `Move(source, target)`, `Trash(source)` (target = `<trash>\<opId>-<yyyyMMdd-HHmmss>\<source path>`, assigned when persisting because it needs the id; the time keeps it unique if the index is ever recreated), `CreateDirectory`, `DeleteDirectoryIfEmpty` (never removes a folder with anything in it). There is no delete step. `JournalStep.Inverse()`: Move ↔ Move back, Trash → Move back, CreateDirectory ↔ DeleteDirectoryIfEmpty.
- **Statuses.** `OperationStatus`: a batch is persisted already `Running` (no "planned but not started" state for recovery to puzzle over) → `Done` | `Failed` (a step threw; the batch stopped) → `RollingBack` → `RolledBack`, or `Abandoned` (the user kept a stopped batch's partial result). `StepStatus`: `Planned` → `Done` (its change is on disk) | `Skipped` (nothing to do: the folder already existed, or wasn't empty) | `Failed`, and `Done` → `RolledBack`.
- **Paths:** relative to the Sims 4 root ("Mods\CC\a.package"), except app-owned locations (the trash), which are absolute. `JournalPaths.Resolve` normalizes with `Path.GetFullPath` and refuses anything outside the root or the trash (path traversal). Long paths (> 260 characters) work and are tested.
- **Pre-flight** (`Preflight.Check`, before anything is persisted): the game is closed (a failed check counts as running), every path resolves inside the root or trash, every source exists and no target does, `Resource.cfg` never moves, and there is free space on a drive that receives copies (+ 64 MB). It walks the steps over a "virtual" file system, so two steps wanting one name are caught. A refusal is an `OperationRefusedException` with sentences for the user; nothing was written.
- **Collisions** are resolved while planning: `OperationPlanner.FreeName` appends ` (2)`, ` (3)`… against the disk and the plan so far. Execution never picks a name, so recovery can trust "target exists and source doesn't".
- **Idempotent steps:** before acting, a move checks whether its effect is already in place (source gone, target there), which is the state a crash between the move and its record leaves; it is then recorded `Done` (not `Skipped`: its effect must be reversed by a roll back or undo). Moves never overwrite.
- **Across volumes** (the trash is on C:, the game folder elsewhere; also whenever a junction or symbolic link is on either path, since the drive letter can't be trusted there and `File.Move` would quietly copy and delete without verification): copy to `<target>.ccpartial`, verify size + XxHash128, rename to the target, then delete the source. A crash after the rename leaves two identical copies; the step finishes by deleting the source. A leftover `.ccpartial` is the app's own and is replaced.
- **Failure:** the step is marked `Failed` with the message and the batch `Failed`. The user can **Retry** (`ResumeAsync`, from the first step not done), **Roll back** (`RollBackAsync`: first records any move that happened but wasn't recorded, then reverses the `Done` steps in reverse order) or **Keep as it is** (`AbandonAsync`; not offered for a batch that is rolling back, which can only be continued). A failed reverse step leaves the batch `RollingBack` with the error; it can be continued later. A roll back also tidies what an unfinished cross-volume move left: its `.ccpartial`, or a complete copy identical to the source that is still there. A stored path that no longer resolves is reported on its step instead of stopping the roll back.
- **Crash recovery:** at start the shell lists batches that are `Running`, `Failed` or `RollingBack` (`OperationRecord.NeedsAttention`) and shows the oldest in a banner with Resume/Retry, Roll back (Continue roll back) and Keep as it is.
- **Undo** (`UndoAsync`) of a `Done` batch is a **new batch** of kind `Undo` (`undo_of` = the original): the inverses of its done steps in reverse order, plus `CreateDirectory` steps for folders a returning file needs that have disappeared since. It goes through the same pre-flight, so if a file was moved again since, the undo is refused instead of guessing. An undone batch shows `UndoneBy` (only while its undo is done or in progress: an undo that was rolled back or abandoned doesn't count, so the original can be undone again). Undo batches can't be undone themselves.
- **Index in step:** `MarkStepAsync` updates the `files` row in the same transaction that records the step (`Data/IndexSync`): a move between Mods and Mods_Disabled updates the row's path, `disabled` flag, depth and placement problems (`ModScanner.PlacementProblems`) and keeps its id, so tags, creator and "date added" survive; a trashed file is soft-removed and comes back to life when restored. A stale row already at the target is replaced by the moved one. A later scan agrees, so nothing is re-inspected.
- **Concurrency:** one batch at a time: a `SemaphoreSlim` inside the app, plus `trash\journal.lock` opened with `FileShare.None` for the whole batch, so a second copy of the app can't resume or roll back a batch the first is still running. While a batch waits for a decision (the recovery banner), new batches (undo included) are refused: they could make its resume or roll back misread the disk. Resume, roll back and undo refuse a batch from another library (its relative paths would point into the wrong root). The shell doesn't start batches while a scan runs. Journal writes never take the caller's cancellation token: a change on disk is always recorded. Cancellation is honoured between steps (the batch stops as `Failed`).
- **Disable / Enable** mirror into `<Sims4>\Mods_Disabled\<same relative path>` and back. Folders are created as steps; on enable, folders the move emptied in `Mods_Disabled` are removed (`DeleteDirectoryIfEmpty`), but empty folders in `Mods` are left alone (they are the user's). **Trash** ("delete") moves files into `%LocalAppData%\SimsModManager\trash\`; nothing is ever deleted for good (purging the trash is a later, separately confirmed feature). **Clear thumbnail cache** trashes `<Sims4>\localthumbcache.package`; the game rebuilds it.
- **Tests** (`Core.Tests/Operations`): moves and trash execute, invert and re-execute idempotently in both volume modes, folder steps on one volume (`StepExecutorTests`), and a cross-volume move never replaces a different file; disable/enable/trash/undo end to end with the index; a crash after a move but before its record (the `AfterStepExecuted` test seam) → resume, and → roll back, for disable and for trash, including a cross-volume trash caught after the rename; a crash during a roll back → continue; a failed step → retry and → roll back; cancellation between steps; undo refused after a file moved again; a second journal refused while one runs; the pending-batch, abandon and library rules; pre-flight refusals; long paths.
### 3.7 Merge / unmerge
- **Merge.**
  1. Build a new DBPF and copy in every resource (key + raw, still-compressed bytes) from the N sources.
  2. Write `MergeManifest` (source file → list of TGIs, source hashes) into the `merges` table, plus a JSON sidecar.
  3. Zip the originals to `merge_archive/`.
  4. Remove the originals from Mods through the journal.
- **Pre-check:** TGI collisions inside the group are shown to the user before merging.
- **Unmerge:** restore the originals from the archive, verify their hashes, and trash the merged file.
- Never merge `.ts4script` or `Tuning` (by default).

### 3.8 Data
- **`Data/Database`**: the DB lives at `Database.DefaultPath()` = `%LocalAppData%\SimsModManager\index.db` (tests and ScanCli `--db` pass their own path). `InitializeAsync` switches to WAL mode and applies the embedded migrations (`Data/Migrations/NNNN_Name.sql`, resource names `Migrations/NNNN_Name.sql`) in order, each in its own transaction with its `schema_version` row. A DB from a newer app version (higher schema version) is refused. Foreign keys are on for every connection, **except while migrating**: the runner turns them off before the transaction (so a table rebuild's `DROP TABLE` can't cascade-delete child rows such as tags or the undo history), runs `PRAGMA foreign_key_check` before committing, and turns them back on. Each connection also sets `synchronous = NORMAL` (crash-safe in WAL).
- **Case-insensitive identity:** paths, creator names and tags have a `*_key` column holding `ToUpperInvariant()` of the value (`Data/IdentityKey`), with the UNIQUE constraint on the key. SQLite's `NOCASE` only folds A-Z, but Windows paths are case-insensitive for all of Unicode, so a Cyrillic or accented folder renamed only in case must map to the same rows. The original column keeps the display casing, which an unchanged file's rescan also updates.
- **Threading:** Microsoft.Data.Sqlite's `*Async` methods run synchronously. `Database.RunAsync` therefore runs every repository call on the thread pool with its own pooled connection, so ViewModels can just `await` repositories without blocking the UI.
- **Tables (`0001_Init.sql`, all `STRICT`):**
  - `libraries`: one row per Sims 4 folder; stores the Resource.cfg depth and `index_version` of the last scan (depth -1 = unknown, e.g. Resource.cfg changed mid-scan, which forces the next scan to be full).
  - `files`: one row per file under Mods or Mods_Disabled (`disabled` = 1; added by `0002_DisabledFiles.sql`, a table rebuild because SQLite can't change a UNIQUE constraint in place). The path is relative to that folder, unique per library by `(disabled, path_key)`, so `Mods\a.package` and `Mods_Disabled\a.package` can coexist. Enums are stored by name, flags (`hints`, `problems`) as integers, times as UTC ticks. Rows are soft-removed (`removed_utc`) so tags and creator assignments survive a file disappearing temporarily.
  - `resources(file_id, type, grp, instance)`: the TGI index for conflict detection (`instance` is the unsigned 64-bit id stored in a signed INTEGER).
  - `creators`, `creator_rules`, `tags`: created now, filled from Phase 7 on (Phase 5 guesses creators in memory, §3.4).
  - `operations`, `operation_steps`: the journal schema (§3.6).
  - `merges`, `profiles`: later migrations.
- **Repositories** (`LibraryRepository`, `FileRepository`, `OperationRepository` for the journal and History) return immutable records (`LibraryInfo`, `IndexedFile`, `CategoryCount`, `LibraryDuplicateGroup`, `LibraryConflict`). SQL lives as constants in each repository. Dapper maps rows onto private row records whose types mirror SQLite's (INTEGER → `long`, TEXT → `string`); the repository converts those to domain records.
- **Writes** go in transactions of `FileRepository.BatchSize` (500) files. Resource rows use one prepared ADO.NET command per batch.
- **Queries:** `QueryAsync(FileQuery)` (category, CAS subcategory, creator, path search with literal `%`/`_`, problem flags; paged), `ListAsync` (every live file of a library, for the library view), `GetResourceTypeCountsAsync` (per file, for the details pane), `GetCategoryCountsAsync`, `GetDuplicatesAsync`, `GetConflictsAsync` (same rules as the in-memory scan; a test checks they agree).
- **Dapper and empty results:** with no rows, an aggregate column (`COUNT(*)`) has no declared type, and Dapper can't map a positional record's constructor. Rows read by aggregate queries are therefore classes with `init` properties (`CountRow`, `TypeCountRow`); a test covers the empty library.
- **Thumbnail disk cache** (`Thumbnails/ThumbnailStore`, not in the DB): `%LocalAppData%\SimsModManager\thumbs\v{FormatVersion}-{contentHash}.img` holds the extracted PNG/JPEG bytes, and a `.none` file remembers "this package has no thumbnail". Files are keyed by content hash, so they survive moves and renames, and nothing is cached for files without a hash. Extraction failures are not remembered (the file may be locked only for now). Files are written directly; a torn write is detected (`ImageFormat.IsComplete`: PNG IEND / JPEG EOI) and re-extracted. Bumping `FormatVersion` orphans old files instead of misreading them.

## 4. App (UI) architecture

```
Program.Main → AppBuilder.Configure<App>().UsePlatformDetect()...StartWithClassicDesktopLifetime
App.OnFrameworkInitializationCompleted (desktop lifetime only; headless tests skip it)
  → ServiceCollection.AddCcOrganizer(Database.DefaultPath(), () => window) + Serilog file provider
  → BuildServiceProvider(ValidateOnBuild) → MainWindow { DataContext = MainWindowViewModel }
  → window.Opened → MainWindowViewModel.StartAsync()      desktop.Exit → container.Dispose()
```
- **DI** (`AppServices.AddCcOrganizer`, shared with a test that validates the container): Core services are singletons (`Database`, `LibraryRepository`, `FileRepository`, `LibraryIndexer`, `GameProcessWatcher`, `OperationRepository`, `JournalOptions` (trash folder; tests pass their own) and one `OperationJournal`, so its one-batch gate covers the app), plus `TimeProvider.System`, `IDialogService`, and a `Func<GamePaths?>` for the default game folder (so tests never look at the real Documents folder). The shell ViewModel is a singleton (one window). Disposable screen ViewModels are never resolved as transients from the root container, because it would keep them until exit. Child ViewModels that need runtime arguments (`FirstRunViewModel`, `ScanProgressViewModel`) are created by the shell. The pane ViewModels (`SidebarViewModel`, `LibraryViewModel`, `DetailsViewModel`) are singletons injected into the shell. `ThumbnailStore` is built by a factory (folder = `ThumbnailStore.DefaultFolder()`, or a test folder), `IThumbnailCache` and `ISystemShell` are singletons.
- **Logging:** `ILogger<T>` everywhere, with `[LoggerMessage]` methods. The app writes `%LocalAppData%\SimsModManager\logs\app-YYYYMMDD.log` (daily, 14 kept, invariant culture). Unhandled exceptions (AppDomain, unobserved tasks, UI dispatcher) are logged as Critical.
- **Shell flow** (`MainWindowViewModel`): `StartAsync` initializes the DB, starts the game watch, and opens the most recently scanned library (`LibraryRepository.ListAsync`). With none, it shows `FirstRunViewModel` as the **overlay**, prefilled with a never-scanned library's folder (a cancelled first scan) or `GamePaths.TryGetDefault()`. First run checks the folder (exists, has `Mods`; the Mods folder itself or a quoted path also work), then the shell swaps the overlay to `ScanProgressViewModel` and runs `LibraryIndexer.IndexAsync` with a `Progress<ScanProgress>` created on the UI thread. Cancel returns to first run (nothing saved) or, on a rescan, back to the shell. Failures show in first run's error line or the shell's `Problem` banner; `StartAsync` never throws. The top-bar Scan button rescans the current library.
- **Overlay:** `MainWindowViewModel.Overlay` (a `ViewModelBase?`) is rendered over a scrim by a `ContentControl`. The `ViewLocator` is an explicit `switch` from ViewModel type to view: compile-checked and trim-safe, unlike the template's reflection lookup.
- **Game indicator:** `GameProcessWatcher.WatchAsync(3 s)` is an `IAsyncEnumerable<bool?>` that yields the current state and then changes. It looks for `TS4_x64` and `TS4_DX9_x64`, and yields `null` when a check fails, then keeps polling. The shell maps this to `GameState` (Checking / NotRunning / Running / Unknown). The pill is green only for NotRunning; Running and Unknown are amber. The pill is display only: batches use the one-off `IsGameRunningAsync` right before they start (rule 4) and must treat a failed check as "running".
- **Disposal:** the container owns the singleton shell and disposes it on exit. `Dispose` only cancels the lifetime token (the CTS is never disposed, so late continuations can still read it), which ends the game watch and any running scan quietly.
- **MVVM:**
  - A View binds to its ViewModel with compiled bindings (`x:DataType`).
  - User actions are `[RelayCommand]` methods. Async commands have built-in cancellation and an "is running" state.
  - `ViewLocator` maps `FooViewModel → FooView`, so navigation swaps ViewModels.
- **Main layout:**
  - `MainWindow` is a 3-column `Grid`: sidebar | library | details. The top bar and status bar are `DockPanel` regions.
  - Each pane is a view with its own ViewModel: `SidebarView` ↔ `SidebarViewModel`, `LibraryView` ↔ `LibraryViewModel`, `DetailsView` ↔ `DetailsViewModel`. The shell wires them: `Sidebar.ScopeSelected → Library.ShowScope`, `Library.SelectionChanged → Details.Show` and the status bar's "N selected".
- **Library (Phase 5):**
  - **In memory.** After a scan or at start (`Load(items, scope)`, one rebuild; the same file ids keep their cards and thumbnails unless the file changed, and the selection is re-announced so the details pane shows the new data), `FileRepository.ListAsync` + `GetDuplicatesAsync` become `LibraryItem`s (built on the thread pool: creator guess, readable name, search key). Filtering by scope (`LibraryScope`: all, recently added, category, CAS subcategory, creator, unknown creator, problems, duplicates) and search, grouping (creator, category, folder) and sorting run in `LibraryQuery`, pure functions. 12,000 items re-filter in a few ms.
  - **Recently added** = first seen after the first scan (plus a minute), and within 30 days.
  - **Search** is debounced: each keystroke cancels a 300 ms `Task.Delay` (through the injected `TimeProvider`). Every word must appear in the name, path or creator.
  - **Virtualized grid:** groups are flattened into rows (`GroupHeaderRow`, `CardRow` of N cards) in an `ItemsControl` with a `VirtualizingStackPanel`, inside a `ScrollViewer` that can't scroll sideways (so the rows have a definite width). The view reports its width (`AvailableWidth`); N = how many 150 px cards with 12 px gaps fit, and the rows are rebuilt only when N changes. Each row's cards sit in a `UniformGrid`. `CardViewModel`s are cached by file id, so selection and thumbnails survive regrouping. Measured in the headless test (12,000 items, Debug): filter or regroup ≈ 250 ms, nearly all of it Avalonia building the ~28 visible cards' controls (the ViewModel part is ~30 ms); ~100 ms with the JIT fully warmed. Scrolling builds one row of cards at a time. If this needs to get faster, the next step is reusing card controls across rows (`ItemsControl` clears a recycled container's content, so cards are rebuilt).
  - **Realization:** the view calls `LibraryRow.Realize/Unrealize` from the `ItemsControl`'s `ContainerPrepared/ContainerClearing` events (keyed by container, since containers are recycled). A realized card asks `IThumbnailCache` for its thumbnail and gives it back when it scrolls away (the count handles a card briefly in two rows during a rebuild; a late result after scrolling away is returned at once).
  - **Selection:** click, Ctrl+click (toggle; also moves the Shift anchor, as in Explorer), Shift+click (range in display order), Ctrl+A, Escape, and "Select all" per group. Selection is pruned to what's visible after a filter change. One context menu on the grid (not one per card: building a menu per card cost ~20% of card build time) acts on the selection; right-clicking an unselected card selects just it first. Show in Explorer runs `explorer.exe /select,` through `ISystemShell`.
  - **Sidebar:** All items / Recently added, categories (Create-a-Sim expands into subcategories, biggest first), the top 8 creators plus Unknown (with "See all"), Problems (red count pill), Duplicates, Disabled, and History (a page, not a filter; no count). Each row is a `NavEntry` with its own Select/Toggle commands, so one data template (`Styles/Templates.axaml`) serves the sidebar and the top bar's Category / Creator / Status chip drop-downs. The chips show the active filter. The Source chip is disabled until Phase 7. The Merged row comes with Phase 8.
  - **Details:** name (from the package's string table when it has one, else the cleaned file name), file name, creator with evidence, category path, problems, a duplicate note, the package's resource types with counts, path, size, modified and added dates, plus Show in Explorer and Copy path. It loads in steps (resource counts, then the name off the UI thread, then the 512 px hero thumbnail), and a newer selection cancels an older load. Several selected items show their count and total size.
- **File operations (Phase 6, `MainWindowViewModel.Operations.cs`):**
  - The panes only ask: the library's context menu (Disable, Enable, Delete (move to trash), plus the Delete key) and the details pane's Disable/Enable button raise `ActionRequested(FileActionRequest)`; History rows and the recovery banner raise `HistoryRequest`s. The shell plans on the thread pool (`OperationPlanner` checks names on disk), runs the batch through `OperationJournal` with a `Progress<OperationProgress>` ("Disabling… 2 / 5" in the status bar), then reloads the library (same ids, so cards and the selection survive) and the journal state.
  - Refusals (game running, a file missing since the scan) and failures go to the `Problem` banner. A batch needing a decision shows the amber recovery banner. After a successful batch that touched Mods, a banner offers to clear the game's thumbnail cache (only when `localthumbcache.package` exists).
  - The status bar shows "● Undo available: “Disabled 3 items”" for the newest batch while it can be undone; clicking it runs `UndoAsync`.
  - Disabled files stay in the library: a grey DISABLED badge and a faded picture (the mockup's `.card.disabled`), a notice and an Enable button in the details pane, and the Disabled sidebar row. `LibraryItem.FullPath` / `RootRelativePath` resolve against `Mods` or `Mods_Disabled`.
  - **History** (sidebar → History) replaces the grid with `HistoryView`: every batch, newest first, with when, file count, a status pill (Done, Undone, Interrupted, Stopped part-way, Rolled back…) and Undo / Resume / Retry / Roll back / Keep as it is where they apply. The mockup has no History frame, so it reuses the library's row and pill styles.
- **Thumbnails:** `IThumbnailCache.AcquireAsync(item, width, ct)` returns a `ThumbnailLease` (a decoded `Bitmap` plus a release callback).
  - Bytes come from `ThumbnailStore` (disk cache, §3.8); decoding uses `Bitmap.DecodeToWidth` at display width (cards 256 px, details 512 px), all on the thread pool. At most 4 loads run at once.
  - The in-memory LRU holds up to 400 bitmaps in all, leased or not; it goes over only while more than that are leased (on screen). A bitmap is disposed only when evicted with no open lease, so a card on screen can never lose its image. Cards with the same content share one bitmap.
  - Only packages the scan could read are opened (`LibraryItem.IsReadablePackage`: not scripts, archives or tray files, not Corrupt / EmptyFile / Unreadable). Placement problems like "too deep" still get a name and thumbnail.
  - Images larger than `PackageDetailsReader.MaxThumbnailSide` (2048 px) are refused before any decoding: `ImageFormat.TryGetSize` reads the size from the PNG IHDR or the JPEG frame header. The byte limit alone isn't enough, because a few compressed KB can declare gigabytes of pixels. The cache checks again before decoding a cache file.
  - Category tints and badges come from style classes: `CategoryStyle` exposes booleans that the views bind to (`Classes.cas`). Small color dots (sidebar swatches, the resource table, creator avatars) are `Color` values from `CategoryStyle.Swatch` and `Labels`; the category hex values there are a second copy of `Tokens.axaml` and must be kept in step with it.
  - **Not yet:** the disk cache has no size limit or clean-up. Files for changed hashes or an old `FormatVersion` stay until the folder is deleted. Worth adding with the settings/maintenance work.
- **Styling:**
  - `Styles/Tokens.axaml` holds the design tokens from the mockup's `:root` CSS variables (colors and brushes, radii, `BoxShadows`, font family and sizes, pane widths and bar heights) as `{StaticResource}`s.
  - `Styles/Controls/*.axaml` (Surfaces, Buttons, Chips, Navigation, Library, Details) use **opt-in classes** named after the mockup's CSS classes (`Button.primary|secondary|ghost|chip`, `.sm/.lg`, `Border.card|modal|nav|tag.cas|gamePill.running`, `TextBlock.heading|muted|mono`), so theme-internal controls keep the Fluent2 look. Hover/pressed/disabled colors target the theme's `/template/ ContentPresenter#PART_ContentPresenter`. The ProgressBar keeps Fluent2's slim template (only its colors are ours).
  - Light theme first; dark later through `ThemeVariant` resource dictionaries.
- **Dialogs and wizard:** `IDialogService` shows modal windows. The Organize Wizard is one `OrganizeWizardViewModel` with a step ViewModel per step (Template → Creators → Preview → Apply).

## 5. Threading model
- UI thread: Avalonia's `Dispatcher.UIThread`. Everything bound to the UI is mutated there.
- Background: `Task.Run` / channel workers inside Core services. Core never knows about the dispatcher. It reports through `IProgress<T>`, and `Progress<T>` automatically posts back to the thread that created it (the UI thread).
- Database calls always run on the thread pool (`Database.RunAsync`), because SQLite's async API is synchronous underneath.
- The cancel button calls `CancellationTokenSource.Cancel()`. Every long loop calls `ct.ThrowIfCancellationRequested()`.

## 6. Testing strategy
- **Core.Tests:**
  - Pure logic (Classifier, CreatorDetector, PlanValidator, FolderTemplate).
  - IO tests in a temp directory (`Path.GetTempPath()/smm-tests/<guid>`) created per test and deleted afterwards.
  - Synthetic `.package` files via TestKit's `PackageBuilder`, which writes DBPFs with chosen TGIs through LlamaLogic (`CasPartWriter` builds CASP bodies, `ScriptBuilder` fake `.ts4script` zips, `TempDirectory` the scratch folder).
- **App.Tests:**
  - ViewModel tests: plain xUnit, `IDialogService`, `IThumbnailCache` and `ISystemShell` substituted with NSubstitute. Shell tests use `ShellHarness` (real Core services on a temp DB and a synthetic sandbox; only dialogs, thumbnails, Explorer and the game check are faked), so first run → scan → library, cancel, failed rescan and restart are tested end to end, and so are the panes (sidebar → library filter, card → details with the in-game name) and file operations (`OperationsShellTests`: disable + undo, the details button, a refusal while the game runs, delete + the thumbnail-cache offer, the recovery banner after a simulated crash, History). `TestItems` builds library items without a DB for the query, sidebar and selection tests.
  - View tests (`Headless/`): one `HeadlessUnitTestSession` running the real `App` with Skia rendering, shared through the `"Avalonia"` collection; each test runs on its UI thread via `AvaloniaSession.RunAsync`. Set `SMM_SNAPSHOT_DIR` to save rendered frames as PNGs for comparing against the mockup. They cover the library with real thumbnails and a real mouse click into the details pane, disabled cards with the Undo link, banners and the History page, a 12,000-item library that must only build a screenful of cards (it also prints load and filter timings), and `ThumbnailCache` decoding, eviction and leases.
- Real-world smoke test (manual): run `ScanCli` against a **copy** of a real Mods folder.

## 7. Build, run, ship
- `dotnet build` / `dotnet test` / `dotnet run --project src/SimsModManager.App`.
- Release: `dotnet publish src/SimsModManager.App -c Release -r win-x64 --self-contained`, then `vpk pack` (Velopack) → installer + update feed.

---

## 8. Skills required (for humans and agents)

### C# / .NET
- **Project system:** SDK-style `.csproj`, `Directory.Build.props`, central package management, TFMs (`net10.0`), `dotnet` CLI.
- **Language:**
  - nullable reference types
  - records and `with`-expressions
  - pattern matching (`switch` expressions, property patterns)
  - `Span<T>` / `ReadOnlySpan<byte>` for binary parsing
  - extension methods
  - LINQ
  - `IAsyncEnumerable<T>` / `await foreach`
- **Async:**
  - `Task`/`ValueTask`
  - `async`/`await` semantics (no blocking)
  - `CancellationToken`, `IProgress<T>`
  - `System.Threading.Channels`, `Parallel.ForEachAsync`
- **IO:**
  - `FileStream` options (`FileOptions.Asynchronous | SequentialScan`)
  - enumerating large trees (`EnumerationOptions`)
  - long paths
  - NTFS alternate data streams
  - `ZipArchive`
- **Hosting:** `Microsoft.Extensions.DependencyInjection` lifetimes (Singleton / Scoped / Transient), `ILogger<T>`, options pattern.
- **Data:** `Microsoft.Data.Sqlite`, Dapper, transactions, WAL, parameterized SQL.
- **Testing:** xUnit (`[Fact]`, `[Theory]`, fixtures), NSubstitute.

### Avalonia
- **XAML basics:** namespaces, markup extensions (`{Binding}`, `{StaticResource}`, `{DynamicResource}`), attached properties (`Grid.Column`).
- **Layout:** `Grid` (star sizing), `DockPanel`, `StackPanel`, `WrapPanel`, `ScrollViewer`, `Border`.
- **Bindings:** compiled bindings with `x:DataType`, binding modes, converters, `$parent` / `#element` binding syntax.
- **Templates:** `DataTemplate`, `ItemsControl`/`ListBox`/`TreeView`, virtualization, `ViewLocator`.
- **Styling:**
  - Styles with **CSS-like selectors** (`Button.primary:pointerover /template/ ContentPresenter`)
  - `ControlTheme`, resources and theme variants (light/dark), `FluentTheme`
- **Custom UI:** `UserControl` vs `TemplatedControl`, styled and direct properties (rarely needed here).
- **Threading:** `Dispatcher.UIThread`.
- **Imaging:** `Bitmap` lifecycle and decoding.
- **Tooling:** DevTools (F12 in debug builds) to inspect the visual tree and styles, XAML previewer (IDE plugin), Avalonia.Headless for tests.
- **MVVM Toolkit:** `ObservableObject`, `[ObservableProperty]` (partial properties), `[RelayCommand]` (sync, async, `CanExecute`), `[NotifyPropertyChangedFor]`, messenger (use sparingly).

### Domain
- The DBPF format and TGI keys; the Sims 4 resource types we use; the `Mods` / `Tray` / `Resource.cfg` rules. See `.claude/skills/sims4-packages/SKILL.md` and `docs/RESEARCH_AND_PLAN.md`.
