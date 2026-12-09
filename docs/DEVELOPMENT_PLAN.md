# Development Plan + .NET / Avalonia Crash Course

This plan has two jobs: build the app in safe, demo-able increments, and **teach you .NET and Avalonia along the way**. Part A is the mental model, mapped onto things you already know. Part B is the phase-by-phase build. Every step says *what we build*, *what you learn*, and *when it's done*.

Agents: work strictly in this order (CLAUDE.md rule 25), and add a "Concept:" note when a step introduces something new.

---

# Part A: The mental model

## A1. Translation table

| You know (web/backend) | .NET / Avalonia equivalent | Notes |
|---|---|---|
| Node/JVM runtime | **.NET runtime (CoreCLR)** | Runs IL bytecode with JIT. Can also be AOT-compiled. |
| `npm` / `pip` / Maven | **NuGet** | Packages from nuget.org |
| `package.json` / `pom.xml` | **`.csproj`** (MSBuild XML) | Lists target framework, package refs, project refs |
| monorepo workspace file | **`.slnx` solution** | Groups projects for IDE and `dotnet build` |
| shared `tsconfig` base / Gradle convention plugin | **`Directory.Build.props`** | Auto-imported by every `.csproj` below that folder |
| lockfile with central versions | **`Directory.Packages.props`** | Central package management: versions in one place |
| `node_modules` / build output | `obj/` (intermediate) and `bin/` (output) | Both git-ignored |
| ESLint + Prettier config | **`.editorconfig`** + Roslyn analyzers | Enforced at build time; `dotnet format` fixes style |
| Babel/TS compiler plugins, codegen | **Source generators** | Generate C# at compile time (used by the MVVM Toolkit) |
| Promises / async-await | **`Task` / `async`-`await`** | Very similar syntax. The difference is threads: see A4. |
| AbortController | **`CancellationToken`** | Passed down explicitly into every async call |
| RxJS / async iterators | `IAsyncEnumerable<T>` + `await foreach`, **Channels** | Channels â‰ˆ Go channels / bounded queues |
| Spring / NestJS DI | **Microsoft.Extensions.DependencyInjection** | Constructor injection; Singleton / Scoped / Transient |
| JSX / HTML templates | **XAML (`.axaml`)** | Declarative UI, compiled to code at build |
| CSS | **Avalonia Styles** | Real selectors: `Button.primary:pointerover` |
| CSS variables / design tokens | **Resources** (`{StaticResource}` / `{DynamicResource}`) | Dynamic = re-evaluated on theme change |
| React component | **`UserControl`** (composition) / **`TemplatedControl`** (reskinnable) | |
| React state + props, MobX observable | **ViewModel + `INotifyPropertyChanged`** + bindings | The UI re-renders bound parts when a property fires a change event |
| `onClick={handler}` | **`Command="{Binding SaveCommand}"`** | Commands also carry `CanExecute` (auto enable/disable) |
| React DevTools | **Avalonia DevTools** (F12 in debug) | Visual tree, styles, bindings |
| Electron | Avalonia | No browser inside: native rendering with Skia, small and fast |

## A2. How a .NET build works (10-second version)
`dotnet build` â†’ MSBuild reads the `.slnx` â†’ for each `.csproj` it restores NuGet packages (into `~/.nuget/packages`, a global cache rather than per-project `node_modules`), runs **source generators** and the **XAML compiler**, and compiles C# with Roslyn into an **assembly** (`.dll` of IL bytecode) in `bin/Debug/net10.0/`. `dotnet run` builds and starts the app. `dotnet publish -r win-x64 --self-contained` bundles the runtime, so the user doesn't need .NET installed.

**TFM** (Target Framework Moniker), e.g. `net10.0`, is "which .NET API surface I compile against", like `target` in tsconfig plus the Node version.

## A3. C# features you'll see constantly
- **Nullable reference types:** `string` vs `string?`. The compiler tracks nulls, and we treat its warnings as errors. It works like TypeScript's `strictNullChecks`.
- **Records:** `public sealed record ModFile(string Path, long Size);` gives immutable data with value equality and `with { Size = 5 }` copies. Like a TS `readonly` type plus structural equality.
- **Pattern matching:** `kind switch { FileKind.Script => â€¦, _ => â€¦ }`, and property patterns like `if (summary is { CaspCount: > 0 })`.
- **Primary constructors:** `public sealed class Scanner(ILogger<Scanner> log) { â€¦ }`. Constructor parameters are usable in the whole class, which makes DI concise.
- **LINQ:** `files.Where(f => f.Size > 0).GroupBy(f => f.Creator)`, i.e. lodash/streams built into the language.
- **`Span<T>`:** a no-copy view over memory, used for fast binary parsing.
- **`partial`:** one class split across files. Source generators fill in the other half.

## A4. Async and threads (the one big difference from JS)
JS has one thread plus an event loop. .NET has a **thread pool** and true parallelism. `await` in .NET means "pause here; continue later, *possibly on another thread*". The exception is UI apps: when you `await` **from the UI thread**, a `SynchronizationContext` brings the continuation back onto the UI thread. That's why ViewModel code can `await` a service and then update bound properties safely.
- CPU or IO-heavy work goes into services, run with `Task.Run` or channel workers.
- **Never `.Result` or `.Wait()`.** It blocks a thread and can deadlock the UI.
- `IProgress<T>` / `Progress<T>`: the background code reports, and the callback runs on the thread that created the `Progress` (the UI thread).
- `CancellationToken` is cooperative: you check it in loops and pass it everywhere.

## A5. How an Avalonia app starts and renders
1. `Program.Main` â†’ `AppBuilder.Configure<App>().UsePlatformDetect()...StartWithClassicDesktopLifetime(args)`. This starts the platform backend (Win32 + Skia renderer) and the **UI thread's dispatcher loop** (the event loop).
2. `App.axaml` loads the theme and styles. `OnFrameworkInitializationCompleted` builds our DI container and creates `MainWindow` with `DataContext = mainViewModel`.
3. **DataContext inheritance:** every child control inherits its parent's `DataContext`. `{Binding SearchText}` means "the `SearchText` property of my DataContext". It's like React context, applied automatically.
4. **Bindings** subscribe to `PropertyChanged` events. When the ViewModel raises `PropertyChanged("SearchText")`, the bound control updates; two-way bindings write back. With **compiled bindings** (`x:DataType`) the XAML compiler checks property names at build time, so a typo is a build error instead of a silent runtime failure.
5. **Templates:** `ItemsControl`/`ListBox` take `ItemsSource` (a collection of ViewModels) and render each item with a `DataTemplate` matched by type, like `items.map(item => <Card {...item}/>)`, chosen by type.
6. **Layout** is two passes, *Measure* (how big do you want to be?) then *Arrange* (here's your space), using panels (`Grid`, `DockPanel`, `StackPanel`). It's closer to flexbox and grid than to absolute positioning.
7. **Styles** apply by selector, like CSS, but on the **logical/visual tree** of controls. `/template/` lets you style parts inside a control's template (like `::part()` in web components).
8. **Virtualization:** a list only creates controls for visible items. That's how a list of 20k CC files stays smooth. Wrapping it in an unconstrained `StackPanel` breaks this.

## A6. MVVM in one picture
```
View (.axaml)  â”€â”€binds toâ”€â”€â–º  ViewModel (C#, observable props + commands)  â”€â”€callsâ”€â”€â–º  Services (Core: scan, DB, organize)
     â–²                                     â”‚
     â””â”€â”€â”€â”€â”€â”€â”€â”€ PropertyChanged â—„â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”˜
```
The View is dumb, the ViewModel is testable without UI, and Core knows nothing about either. CommunityToolkit.Mvvm's `[ObservableProperty]` and `[RelayCommand]` source generators write the boilerplate.

---

# Part AÂ½: Testing without The Sims 4 installed

The app only **reads and moves files**, so nearly all of it can be built and tested on a PC without the game. Four layers of test data:

| Layer | What | Needs game? | Used for |
|---|---|---|---|
| 1. Synthetic | TestKit's `PackageBuilder` writes tiny `.package` files with chosen TGIs from test code; a `.ts4script` is just a ZIP | No | Unit tests (committed, run in CI) |
| 2. Fake Sims 4 folder | `tools/SimsModManager.SandboxGen` creates `D:\SimsSandbox\The Sims 4\` with a messy `Mods` tree (nested "new stuff" folders, scripts too deep, tray files in Mods, duplicates, zips, junk), plus `Resource.cfg` and `GameVersion.txt` | No | Manual testing of the whole app; resettable in one command |
| 3. Real CC samples | ~100â€“300 free CC files downloaded by you through a browser from TSR, CurseForge, Tumblr and free Patreon posts, dropped into the sandbox's Mods. A browser download also adds the `Zone.Identifier` stream, so **creator/source detection gets tested with real data**. Or ask her for a zip of her `Mods` folder, the best dataset there is. | No | Verifying resource type IDs, thumbnails, classification and creator detection on real files. Kept in `tests/fixtures/private/` (git-ignored) |
| 4. In-game check | Whether the game still loads everything after organize or merge | **Yes** | Phases 7â€“8 acceptance. The Sims 4 **base game is free** (EA app or Steam), so you can install it yourself, or test on her PC after a backup. |

Notes:
- The app's Sims 4 folder is a **setting**. In development it points at the sandbox, never at a real install.
- "Game is running" detection is `GameProcessWatcher`, whose constructor takes the check as a `Func<bool>`, so tests fake it. For manual testing, any process renamed `TS4_x64.exe` will trigger it.
- **Sims 4 Studio** (free) opens `.package` files and shows resource types and IDs. Use it to cross-check `ResourceTypes.cs`. It doesn't need the game installed for that.

# Part B: The build, phase by phase

Each phase ends in something you can run. Estimated effort assumes evenings and an experienced dev new to .NET.

## Phase 0: Tooling (Â½ evening)
**Build**
1. Install the **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`) and **Git** (`winget install Git.Git`). Neither is installed on this machine yet.
2. Pick an IDE:
   - **JetBrains Rider**: free for non-commercial use; best Avalonia previewer via plugin.
   - **Visual Studio 2026** with the Avalonia extension.
   - **VS Code** with C# Dev Kit and the Avalonia extension.
3. `dotnet new install Avalonia.Templates`.
4. `git init`, with a `.gitignore` from `dotnet new gitignore`.

**Learn:** SDK vs runtime (the SDK = compiler + CLI + runtime; users only need the runtime, or nothing if self-contained); the `dotnet` CLI as your single entry point (`new`, `build`, `run`, `test`, `publish`, `add package`).

**Done when:** `dotnet --list-sdks` shows 10.x, and the IDE opens a hello-world.

## Phase 1: Solution skeleton (1 evening)
**Build**
1. `dotnet new sln -n SimsModManager` (creates `.slnx`).
2. `dotnet new classlib -o src/SimsModManager.Core`
3. `dotnet new avalonia.mvvm -o src/SimsModManager.App` (Avalonia template; then strip the sample code)
4. `dotnet new console -o tools/SimsModManager.ScanCli`
5. `dotnet new xunit -o tests/SimsModManager.Core.Tests`, plus `tests/SimsModManager.App.Tests`.
6. `dotnet sln add â€¦` for all projects, and `dotnet add <proj> reference <proj>` following the dependency rule (Appâ†’Core, ScanCliâ†’Core, Testsâ†’targets).
7. `Directory.Build.props`: `TargetFramework=net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `LangVersion=latest`, `AnalysisLevel=latest-recommended`.
8. `Directory.Packages.props` with `ManagePackageVersionsCentrally=true`. Move all package versions there.
9. `.editorconfig` (file-scoped namespaces, `var` preferences, naming rules).

**Learn:**
- How `.csproj` files are tiny because `Directory.Build.props` is auto-imported up the folder tree.
- Project references vs package references.
- Why warnings-as-errors plus nullable gives you "TypeScript strict mode" guarantees.
- The `obj/` and `bin/` folders.

**Done when:** `dotnet build` passes with 0 warnings, `dotnet test` runs (one dummy test), and `dotnet run --project src/SimsModManager.App` opens an empty window.

## Phase 2: Core domain + scanner, console only (4â€“6 evenings)
**Build**
1. Domain types as `record`s and `enum`s: `FileKind`, `ModFile`, `PackageSummary`, `Category`, `Classification`.
2. `GamePaths` (find the Sims 4 folder, with an override) and `ResourceCfg` (parse the depth limit).
3. `FileScanner`: enumerate `Mods` recursively with `Directory.EnumerateFiles` and `EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }` as an `IAsyncEnumerable<FileInfo>`.
4. `Hashing`: stream the file through `XxHash128` with a pooled buffer.
5. `PackageInspector`: open with LlamaLogic `DataBasePackedFile`, collect the keys, count them per type, and return a `PackageSummary`. **Verify `ResourceTypes.cs` against real files** in `tests/fixtures/private/`.
6. `ScriptInspector`: `ZipArchive` â†’ list the top-level modules.
7. `Classifier` (pure) with `[Theory]` tests for each category.
8. `ScanService`: pipeline with `Channel<T>` (producer â†’ N inspectors â†’ collector), `IProgress<ScanProgress>`, `CancellationToken`.
9. `ScanCli`: `scan <path>` prints counts per category, scripts too deep, tray files in Mods, corrupt files and duplicate groups.
10. Tests: `tests/SimsModManager.TestKit` `PackageBuilder` (writes synthetic DBPFs with chosen TGIs), plus classifier and scanner tests in temp directories.
11. `tools/SimsModManager.SandboxGen`: `sandboxgen create|reset <path>` builds the fake Sims 4 folder (Part AÂ½, layer 2) from synthetic packages, plus anything in `tests/fixtures/private/`.

**Learn:**
- records and pattern matching
- `IAsyncEnumerable` / `await foreach`
- `Channel<T>` producer/consumer with bounded capacity (backpressure)
- `Parallel.ForEachAsync`
- `using` / `IDisposable` (deterministic cleanup, like try-with-resources)
- `ArrayPool<byte>` for buffer reuse
- xUnit `[Fact]` vs `[Theory]`/`[InlineData]`
- adding a NuGet package (`dotnet add package` â†’ the central version file)

**Done when:** the CLI scans a **copy** of her Mods folder, every file is classified or flagged, and the report looks right. **Show it to her.** It's already useful.

## Phase 3: Persistence (2â€“3 evenings)
**Build**
1. `Database`: opens SQLite at `%LocalAppData%\SimsModManager\index.db`, enables WAL, and runs the embedded `Migrations/*.sql` in order.
2. `0001_Init.sql`: `files`, `resources`, `creators`, `creator_rules`, `operations`, `operation_steps`, `tags`, `schema_version`.
3. Repositories with Dapper. Bulk upsert in batched transactions (e.g. 500 rows each).
4. Incremental scan: skip unchanged `(size, mtime)`, and mark missing files as removed.
5. Queries: by category, by creator, search, duplicates (`GROUP BY hash HAVING COUNT>1`), TGI conflicts.

**Learn:**
- ADO.NET (`DbConnection`/`DbCommand`, the JDBC equivalent)
- Dapper's `QueryAsync<T>` mapping rows onto records
- parameterized SQL
- transactions and why batching matters in SQLite
- embedded resources (shipping the `.sql` files inside the DLL)

**Done when:** a second scan of an unchanged folder takes seconds, and the queries are covered by tests.

## Phase 4: App shell, DI, theme (2â€“3 evenings)
**Build**
1. `App.axaml.cs`: build a `ServiceCollection` and register Core services (Singletons), ViewModels (Transient) and app services (DialogService, ThumbnailCache).
2. `ViewLocator`, `ViewModelBase : ObservableObject`.
3. `Styles/Tokens.axaml`: port the colors, radii, spacing and type sizes from the mockup's CSS variables. Control styles for `Button.primary`, `Border.card`, chips, badges, sidebar items.
4. `MainWindow`: 3-column `Grid` (sidebar 260 | `*` | details 320), top bar, status bar, all with placeholder content.
5. First-run flow: a folder picker for the Sims 4 directory, then the first scan with a progress overlay and Cancel.
6. Game-running indicator (polls the process every few seconds; a pill in the top bar).

**Learn:**
- the Avalonia app lifetime
- DI registration and lifetimes
- XAML namespaces and `x:Class`
- `Grid` star sizing
- resources and Static vs Dynamic
- styles and selectors
- `[ObservableProperty]` / `[RelayCommand]` source generators (press F12 in the IDE to see the generated code)
- `AsyncRelayCommand` with cancellation
- DevTools (F12)

**Done when:** the app opens, the first-run scan works with progress and cancel, and the shell visually matches the Figma frame 01 layout (empty panes).

## Phase 5: Library view, the main UI (4â€“6 evenings)
**Build**
1. Sidebar ViewModel: the categories tree (Create-a-Sim â†’ Hairâ€¦), the creators list, and Problems / Duplicates / Disabled with counts. Selecting one sets the library filter.
2. LibraryViewModel: filter state (search, category, creator, source, status), "Group by: Creator | Category | Folder", and sorting. A debounced search (300 ms).
3. **Virtualized grouped grid:** flatten into `GroupHeaderRow` / `CardRow` and recompute cards per row on resize (see the `avalonia-ui` skill).
4. `ThumbnailCache`: extract the thumbnail resource â†’ PNG disk cache â†’ `Bitmap.DecodeToWidth`, an LRU in memory, cancellation for off-screen rows.
5. Details panel: name (STBL), creator + evidence, category path, a "package contents" table (resource type counts), path, size, date, and actions (Reveal in Explorer, etc.; Disable comes in Phase 6).
6. Multi-select (Ctrl/Shift) and a context menu.

**Learn:**
- `ItemsControl`/`ListBox` + `DataTemplate`s chosen by type
- virtualization and why containers matter
- `ObservableCollection<T>` vs replacing lists
- `Bitmap` lifecycle and disposal
- debouncing with `CancellationTokenSource` (or `System.Reactive`, if you like Rx)
- `TreeView` with hierarchical templates
- `ContextMenu`, keyboard gestures

**Done when:** her real (copied) library of 10k+ files scrolls smoothly; grouping by creator or category works; the details panel is correct. It matches Figma frame 01.

## Phase 6: Safe operations: journal, disable, undo (3â€“4 evenings)
**Build** (follow the `safe-file-operations` skill exactly)
1. `OperationJournal` with step executors and inverses; crash recovery at startup.
2. Disable/Enable (mirror into `Mods_Disabled`), Trash, the History screen with Undo.
3. Pre-flight checks (game running, paths, space, collisions).
4. The "Clear thumbnail cache" offer after changes.

**Learn:**
- designing for crash-safety (write-ahead journaling, the same idea as a DB WAL)
- idempotency
- `Path` APIs and normalization
- testing with temp directories
- `IDisposable` cleanup in tests

**Done when:** tests cover execute, undo, and a crash in the middle with recovery, and the UI can disable, enable and undo a multi-file selection.

## Phase 7: Creator detection + Organize Wizard, the headline feature (5â€“7 evenings)
**Build**
1. `ZoneIdentifierReader` (the NTFS ADS), filename patterns, folder hints, zip-sibling grouping, user rules; `CreatorDetector` with scoring and an evidence list. Many `[Theory]` tests with real-world-looking filenames.
2. Creator review screen (Figma frame 03): table, confidence bars, Confirm / Rename / Merge intoâ€¦, the Unknown panel with suggestions, "Create rule from prefix".
3. `FolderTemplate` engine (`{Category}/{Subcategory}/{Creator}`) with name sanitizing.
4. `OrganizePlanner` + `PlanValidator` (all invariants), with property-style tests that every valid plan respects the invariants.
5. Preview screen (Figma frame 02): template cards, rules checklist, a before/after tree diff with color states, summary counts, conflicts. Apply = one journaled batch (+ optional backup zip first).
6. The wizard shell: stepper, Back/Next, cancel safety.

**Learn:**
- regex in .NET (`[GeneratedRegex]`, the source-generated, fast form)
- NTFS alternate data streams
- wizard navigation with ViewModel composition
- `TreeView` for diffs
- `ZipFile.CreateFromDirectory` for backups with progress

**Done when:** she can organize a copy of her real folder by Category/Creator, the game loads everything correctly afterwards (**test in-game**), and one click of Undo restores the original layout exactly.

## Phase 8: Duplicates, problems, merge / unmerge (4â€“6 evenings)
**Build**
1. Duplicates screen: hash groups, side-by-side cards, "keep newest / keep organized".
2. Problems screen: grouped cards with "Fix all" actions (all journaled).
3. `Merger` / `Unmerger` with manifest and archive; TGI pre-check; size cap.
4. Merged view with Unmerge.

**Learn:**
- writing binary formats through a library
- streaming large files without loading them into memory
- `ZipArchive` write mode
- progress for multi-stage operations

**Done when:** merge â†’ the game loads the items â†’ unmerge â†’ the restored files are hash-identical to the originals.

## Phase 9: Power features (pick by her priorities)
Profiles/loadouts, an Import inbox (drag & drop downloaded zips â†’ extract â†’ classify â†’ place), the 50/50 bisect helper, the post-patch script check (`GameVersion.txt`), a lastException viewer, tags and notes, dark theme.

**Learn:** drag & drop in Avalonia, `FileSystemWatcher`, theme variants.

## Phase 10: Ship it (1â€“2 evenings)
**Build**
1. `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true` (try `PublishReadyToRun` for faster startup).
2. Velopack: `vpk pack` â†’ `Setup.exe`, plus an update feed on GitHub Releases.
3. Serilog file logs in `%LocalAppData%\SimsModManager\logs`, and an "Open logs folder" button.
4. App icon, version in the About box, first-run tips.

**Learn:**
- framework-dependent vs self-contained vs single-file vs ReadyToRun vs Native AOT (and why Avalonia + reflection-free compiled bindings make AOT feasible later)
- code signing basics (SmartScreen warnings on unsigned apps)

**Done when:** she installs it from a `Setup.exe` on her own PC and it updates itself.

---

## Suggested learning resources
- Microsoft Learn: "C# for experienced developers" / "What's new in C# 14", and the "Asynchronous programming" articles.
- docs.avaloniaui.net: Getting started, Data binding, Styling, Controls reference (**pick the v12 docs**).
- CommunityToolkit.Mvvm docs (Microsoft Learn): ObservableProperty, RelayCommand.
- Avalonia samples on GitHub (ControlCatalog is the best interactive reference: run it locally).
