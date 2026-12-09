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
    Packages/        ResourceTypes, PackageInspector, PackageSummary, ThumbnailExtractor, CasPartReader
    Scripts/         ScriptInspector (.ts4script ZIP listing)
    Classification/  Category, Classifier, CreatorDetector, CreatorRule, Confidence
    Organizing/      FolderTemplate, OrganizePlanner, PlanValidator (invariants), MovePlan
    Operations/      OperationJournal, OperationBatch, OperationStep, Disabler, TrashService
    Merging/         Merger, MergeManifest, Unmerger
    Data/            Database, Migrations (+ Migrations/*.sql embedded), LibraryRepository, FileRepository, query records
    Scanning/        ModScanner (pipeline), LibraryIndexer (incremental scan into the DB), ModFile, ScanResult
  SimsModManager.App/
    Program.cs, App.axaml(.cs)       ← entry point, theme, builds the DI container, start-up/exit wiring
    AppServices.cs                   ← DI registrations (AddCcOrganizer), shared with tests
    Views/           MainWindow, FirstRunView, ScanProgressView; later LibraryView, DetailsPanel, OrganizeWizard/…, Dialogs/…
    ViewModels/      MainWindowViewModel (shell), FirstRunViewModel, ScanProgressViewModel, GameState, Formatting; later LibraryViewModel, CardViewModel, …
    Services/        IDialogService/DialogService, AppLogging (Serilog file); later NavigationService, ThumbnailCache, ClipboardService
    Styles/          Tokens.axaml (colors, radii, spacing from the Figma), Controls/*.axaml
    Converters/
    ViewLocator.cs
tools/
  SimsModManager.ScanCli/            ← console app: scan a folder, print a report
  SimsModManager.SandboxGen/         ← creates/resets a fake, messy "The Sims 4" folder (marker file guards deletes)
tests/
  SimsModManager.TestKit/            ← PackageBuilder, CasPartWriter, ScriptBuilder, TempDirectory (shared by tests + SandboxGen)
  SimsModManager.Core.Tests/
  SimsModManager.App.Tests/
```

**The dependency rule:** `App → Core`, `ScanCli → Core`, `Tests → (Core | App)`. Core depends on nothing project-local and has no UI packages.

## 3. Core components

### 3.1 Scanning pipeline
`Scanning/ModScanner.ScanAsync(GamePaths, ScanOptions, IProgress<ScanProgress>, ct)` → `ScanResult` (files, duplicate groups, TGI conflicts, skipped paths). Per file: `ContentHasher` (XxHash128), `PackageInspector` / `ScriptInspector`, `Classifier`, plus placement checks into `FileProblems`. `Scanning/LibraryIndexer.IndexAsync` wraps it for incremental scans into the DB (§3.8).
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
- Resource bodies (CASP body type, STBL names, thumbnails) are read **on demand** by `CasPartReader`, `StringTableReader` and `ThumbnailExtractor`, either while classifying (CASP and a little STBL) or lazily when the UI needs them (thumbnails).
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

### 3.5 Organizing
- `OrganizePlanner` takes the files, a `FolderTemplate` (e.g. `{Category}/{Creator}`) and options, and returns a `MovePlan` (a list of from→to moves).
- `PlanValidator` enforces the CLAUDE.md invariants (script depth, script+package pairing, max depth, tray routing, `Resource.cfg`, name collisions → `" (2)"` suffix). The planner output is **always** validated before it is shown or executed.
- The UI renders the `MovePlan` as a before/after tree. Executing it means `OperationJournal.ExecuteAsync(plan)`.

### 3.6 Operation journal (safety core)
```
operations(id, library_id, kind, description, status, undo_of, created_utc, started_utc, finished_utc)
operation_steps(id, operation_id, seq, action, source_path, target_path, status, error, done_utc)
```
Schema in `0001_Init.sql`. Status/action values are C# enums stored by name (validated in C#, not CHECK lists, so new values never need a table rebuild): `OperationStatus` Planned → Running → Done | Failed, and Failed/Running → RollingBack → RolledBack; `StepStatus` Planned → Done | Skipped (already effectively done on resume) | Failed, and Done → RolledBack.

1. The whole batch is persisted as `Planned` **before** touching any file. Every `target_path` is final at this point: collision suffixes (` (2)`) are resolved while planning, never during execution, so recovery can trust "target exists and source doesn't".
2. Steps run in order, and each step is marked done as it completes.
3. On startup, a `Running` **or `RollingBack`** batch means a crash: the user is offered **Resume** or **Roll back** (a crashed rollback can only be continued).
4. Paths are relative to the Sims 4 root, except locations the app owns (trash, temp merge output), which are absolute.
5. **Undo** = execute the inverse steps in reverse order.
6. Disabled files go to `<Sims4>\Mods_Disabled\<same relative path>`. Trash goes to `%LocalAppData%\SimsModManager\trash\<opId>\`.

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
  - `files`: one row per file under Mods (path relative to Mods, unique per library by `path_key`). Enums are stored by name, flags (`hints`, `problems`) as integers, times as UTC ticks. Rows are soft-removed (`removed_utc`) so tags and creator assignments survive a file disappearing temporarily.
  - `resources(file_id, type, grp, instance)`: the TGI index for conflict detection (`instance` is the unsigned 64-bit id stored in a signed INTEGER).
  - `creators`, `creator_rules`, `tags`: created now, filled from Phase 5 on.
  - `operations`, `operation_steps`: the journal schema (§3.6).
  - `merges`, `profiles`: later migrations.
- **Repositories** (`LibraryRepository`, `FileRepository`) return immutable records (`LibraryInfo`, `IndexedFile`, `CategoryCount`, `LibraryDuplicateGroup`, `LibraryConflict`). SQL lives as constants in each repository. Dapper maps rows onto private row records whose types mirror SQLite's (INTEGER → `long`, TEXT → `string`); the repository converts those to domain records.
- **Writes** go in transactions of `FileRepository.BatchSize` (500) files. Resource rows use one prepared ADO.NET command per batch.
- **Queries:** `QueryAsync(FileQuery)` (category, CAS subcategory, creator, path search with literal `%`/`_`, problem flags; paged), `GetCategoryCountsAsync`, `GetDuplicatesAsync`, `GetConflictsAsync` (same rules as the in-memory scan; a test checks they agree).

## 4. App (UI) architecture

```
Program.Main → AppBuilder.Configure<App>().UsePlatformDetect()...StartWithClassicDesktopLifetime
App.OnFrameworkInitializationCompleted (desktop lifetime only; headless tests skip it)
  → ServiceCollection.AddCcOrganizer(Database.DefaultPath(), () => window) + Serilog file provider
  → BuildServiceProvider(ValidateOnBuild) → MainWindow { DataContext = MainWindowViewModel }
  → window.Opened → MainWindowViewModel.StartAsync()      desktop.Exit → container.Dispose()
```
- **DI** (`AppServices.AddCcOrganizer`, shared with a test that validates the container): Core services are singletons (`Database`, `LibraryRepository`, `FileRepository`, `LibraryIndexer`, `GameProcessWatcher`), plus `TimeProvider.System`, `IDialogService`, and a `Func<GamePaths?>` for the default game folder (so tests never look at the real Documents folder). The shell ViewModel is a singleton (one window). Disposable screen ViewModels are never resolved as transients from the root container, because it would keep them until exit. Child ViewModels that need runtime arguments (`FirstRunViewModel`, `ScanProgressViewModel`) are created by the shell. `ThumbnailCache` is registered when it exists (Phase 5).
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
  - The library list is **virtualized**: groups are flattened into rows (`GroupHeaderRow`, `CardRow` with N cards) inside a `ListBox`/`ItemsControl` with a `VirtualizingStackPanel`. This gives "grid with group headers" while only realizing visible rows.
- **Thumbnails:** a `ThumbnailCache` service.
  - Disk cache at `%LocalAppData%\SimsModManager\thumbs\<hash>.png`, plus an in-memory LRU of decoded `Bitmap`s.
  - Loads asynchronously and decodes at display size (`Bitmap.DecodeToWidth`).
- **Styling:**
  - `Styles/Tokens.axaml` holds the design tokens from the mockup's `:root` CSS variables (colors and brushes, radii, `BoxShadows`, font family and sizes, pane widths and bar heights) as `{StaticResource}`s.
  - `Styles/Controls/*.axaml` (Surfaces, Buttons, Chips, Navigation) use **opt-in classes** named after the mockup's CSS classes (`Button.primary|secondary|ghost|chip`, `.sm/.lg`, `Border.card|modal|nav|tag.cas|gamePill.running`, `TextBlock.heading|muted|mono`), so theme-internal controls keep the Fluent2 look. Hover/pressed/disabled colors target the theme's `/template/ ContentPresenter#PART_ContentPresenter`. The ProgressBar keeps Fluent2's slim template (only its colors are ours).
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
  - ViewModel tests: plain xUnit, `IDialogService` substituted with NSubstitute. Shell tests use `ShellHarness` (real Core services on a temp DB and a synthetic sandbox; only dialogs and the game check are faked), so first run → scan → library, cancel, failed rescan and restart are tested end to end.
  - View tests (`Headless/`): one `HeadlessUnitTestSession` running the real `App` with Skia rendering, shared through the `"Avalonia"` collection; each test runs on its UI thread via `AvaloniaSession.RunAsync`. Set `SMM_SNAPSHOT_DIR` to save rendered frames as PNGs for comparing against the mockup.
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
