# Technical Description

*Status: target architecture, nothing implemented yet. Keep this file in sync with the code (CLAUDE.md rule 28).*

## 1. Stack

| Concern | Choice | Why |
|---|---|---|
| Runtime | **.NET 10 (LTS)**, C# 14 | Long-term support until late 2028; current language features. .NET 11 (the Avalonia template default) is a short-term release, so we deliberately stay on 10. |
| UI | **Avalonia 12.2.x** + Fluent2 theme (`Avalonia.Themes.Fluent2`) | Cross-platform XAML UI (Windows now, macOS possible later); WPF-like model, CSS-like styling |
| MVVM | **CommunityToolkit.Mvvm** | Source generators remove `INotifyPropertyChanged` boilerplate; Microsoft-maintained, MIT |
| DI / config / logging | **Microsoft.Extensions.*** (Hosting, DependencyInjection, Logging) + Serilog file sink | The standard .NET plumbing |
| Sims 4 packages | **LlamaLogic.Packages** | Reads and writes DBPF with Maxis compression; lazy resource loading |
| Database | **SQLite** via Microsoft.Data.Sqlite + **Dapper** | A local index of 10k–100k files; explicit SQL is easier to reason about and faster for bulk inserts than an ORM |
| Hashing | **System.IO.Hashing** (XxHash3/XxHash128) | Very fast non-crypto hash for duplicate detection |
| Tests | **xUnit**, **Avalonia.Headless.XUnit**, NSubstitute | Unit and headless UI tests |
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
    Data/            Database, Migrations/*.sql, repositories (FileRepository, CreatorRepository, …)
    Scanning/        ScanService (orchestrates the pipeline), ScanProgress
  SimsModManager.App/
    Program.cs, App.axaml(.cs)       ← entry point, DI container, theme
    Views/           MainWindow, LibraryView, DetailsPanel, OrganizeWizard/…, Dialogs/…
    ViewModels/      MainWindowViewModel, LibraryViewModel, CardViewModel, …
    Services/        DialogService, NavigationService, ThumbnailCache, ClipboardService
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
**Implemented (Phase 2):** `Scanning/ModScanner.ScanAsync(GamePaths, ScanOptions, IProgress<ScanProgress>, ct)` → `ScanResult` (files, duplicate groups, TGI conflicts). Per file: `ContentHasher` (XxHash128), `PackageInspector` / `ScriptInspector`, `Classifier`, plus placement checks into `FileProblems`. The DB writer arrives in Phase 3; until then results are in memory.
```
producer task ──► [bounded Channel<FileInfo>] ──► Parallel.ForEachAsync (N inspectors) ──► results ──► (Phase 3: DB writer, batched txn)
 (enumerate)                                       (hash, PackageInspector,
                                                    ScriptInspector, Classifier)
```
- **Incremental:** a file is re-inspected only if `(size, mtime)` changed since the last scan. Files that disappeared are marked removed.
- **Parallelism:** `System.Threading.Channels` with bounded capacity, so a slow disk doesn't fill memory. Inspectors run at `Environment.ProcessorCount` parallelism. There is a single DB writer, because SQLite has one writer at a time.
- **Errors:** a per-file try/catch records the innermost exception message in `ModFile.Error` and sets `FileProblems.Corrupt` (truncated or not a real Sims 4 file) or `FileProblems.Unreadable` (locked by another program or access denied: the file may be fine, so it is never offered for clean-up). Cancellation is never turned into either. A locked `Resource.cfg` falls back to depth 5. The scan never aborts on a bad file. (Logging arrives with DI in Phase 3.)
- **Untrusted sizes:** resource sizes come from the package's own index, so `PackageInspector` skips CASP bodies larger than `MaxCasPartBytes` (1 MiB) instead of letting a corrupt index trigger a multi-GB allocation.
- **Duplicates / conflicts:** duplicates group by `(XxHash128, size)`. A TGI conflict is the same resource key in two or more loaded packages whose contents differ: string tables and too-deep packages are excluded, and with `ComputeHashes = false` every shared key counts.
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
operations(id, created_at, kind, status[Planned|Running|Done|RolledBack|Failed], description)
operation_steps(op_id, seq, action[Move|Trash|WriteFile|...], from_path, to_path, status)
```
1. The whole batch is persisted as `Planned` **before** touching any file.
2. Steps run in order, and each step is marked done as it completes.
3. On startup, a `Running` batch means a crash: the user is offered **Resume** or **Roll back**.
4. **Undo** = execute the inverse steps in reverse order.
5. Disabled files go to `<Sims4>\Mods_Disabled\<same relative path>`. Trash goes to `%LocalAppData%\SimsModManager\trash\<opId>\`.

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
- The DB lives at `%LocalAppData%\SimsModManager\index.db`. It uses WAL mode and runs migrations at startup (`Migrations/0001_Init.sql`, …, with a `schema_version` table).
- Main tables:
  - `files`
  - `resources(file_id, type, group, instance)`, for conflicts and duplicates
  - `creators`
  - `creator_rules`
  - `tags`
  - `operations`, `operation_steps`
  - `merges`
  - `profiles`
- Repositories return immutable records. SQL lives next to each repository.

## 4. App (UI) architecture

```
Program.Main → AppBuilder.Configure<App>().UsePlatformDetect()...StartWithClassicDesktopLifetime
App.OnFrameworkInitializationCompleted → build the DI container → MainWindow { DataContext = MainWindowViewModel }
```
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
  - `Styles/Tokens.axaml` holds the design tokens from the Figma/mockup (colors, radii, spacing, typography) as resources.
  - Control styles use selectors (`Button.primary`, `Border.card:pointerover`).
  - Light theme first; dark later through `ThemeVariant` resource dictionaries.
- **Dialogs and wizard:** `IDialogService` shows modal windows. The Organize Wizard is one `OrganizeWizardViewModel` with a step ViewModel per step (Template → Creators → Preview → Apply).

## 5. Threading model
- UI thread: Avalonia's `Dispatcher.UIThread`. Everything bound to the UI is mutated there.
- Background: `Task.Run` / channel workers inside Core services. Core never knows about the dispatcher. It reports through `IProgress<T>`, and `Progress<T>` automatically posts back to the thread that created it (the UI thread).
- The cancel button calls `CancellationTokenSource.Cancel()`. Every long loop calls `ct.ThrowIfCancellationRequested()`.

## 6. Testing strategy
- **Core.Tests:**
  - Pure logic (Classifier, CreatorDetector, PlanValidator, FolderTemplate).
  - IO tests in a temp directory (`Path.GetTempPath()/smm-tests/<guid>`) created per test and deleted afterwards.
  - Synthetic `.package` files via TestKit's `PackageBuilder`, which writes DBPFs with chosen TGIs through LlamaLogic (`CasPartWriter` builds CASP bodies, `ScriptBuilder` fake `.ts4script` zips, `TempDirectory` the scratch folder).
- **App.Tests:** ViewModel tests (plain xUnit, services mocked with NSubstitute), plus a few `[AvaloniaFact]` headless tests that a view renders and binds.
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
