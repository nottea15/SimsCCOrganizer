# Sims 4 Mod Manager: Research, Feature Spec & Build Plan

*Written 2026-12-09. Community facts were checked against forum and tool sources (links at the end). Anything marked **(verify)** should be confirmed against real files before you rely on it.*

---

## 1. How Sims 4 mods actually work (the parts that matter for us)

### Where things live
```
Documents\Electronic Arts\The Sims 4\
├── Mods\                  ← everything the game loads (CC + mods)
│   └── Resource.cfg       ← tells the game how deep to scan for .package files
├── Tray\                  ← saved Sims/households/lots/rooms from the Gallery or library
├── saves\
├── localthumbcache.package← thumbnail cache. Delete it after changing mods
├── lastException.txt      ← error logs written by the game / MCCC / Better Exceptions
├── lastUIException.txt
└── GameVersion.txt        ← current game build (used to detect "a patch just happened")
```
The Documents path can be moved, e.g. by OneDrive. Let the user pick the folder and auto-detect it as the default. The community also warns against keeping Mods inside OneDrive.

### File types the manager has to understand
| Extension | What it is | Rules |
|---|---|---|
| `.package` | A **DBPF archive** holding many "resources", each identified by a **TGI key** (Type, Group, Instance). This covers CC clothes, hair, furniture, and tuning mods. | Can sit in nested subfolders (community reports range from 4 to 6 levels, controlled by `Resource.cfg`). |
| `.ts4script` | A renamed **ZIP** of compiled Python (`.pyc`). Script mods such as MCCC, WickedWhims and UI Cheats. | **Can only be at most 1 folder deep** (`Mods\X\file.ts4script`). This is the #1 thing people break when they "organize". |
| `.trayitem`, `.blueprint`, `.bpi`, `.householdbinary`, `.hhi`, `.sgi`, `.room`, `.rmi` | Downloaded Sims, lots and rooms | Belong in **Tray**, not Mods. People often drop them in Mods by mistake. |
| `.zip`, `.rar`, `.7z` | Raw downloads | Must be extracted. The game ignores them. |
| `.txt`, `.html`, `.url`, `.jpg` | Readmes and junk from downloads | Harmless, but clutter. |
| `.package` + `.ts4script` with the same name | A script mod with tuning | **Must stay together in the same folder.** |

### Inside a .package (what lets us categorize automatically)
A package is a header, a list of resources and an index table. Reading only the **index** (the list of TGI keys) is fast and is enough to classify most files:

| Resource type (hex) | Meaning | So the file is probably… |
|---|---|---|
| `0x034AEECB` CASP | CAS Part | Create-a-Sim CC (hair, clothes, makeup…). The CASP data contains a **body type** field that gives the exact category: hair, top, bottom, full body, shoes, earrings, etc. |
| `0xC0DB5AE7` OBJD | Object Definition | Build/Buy object |
| `0x319E4F1D` COBJ | Catalog Object | Build/Buy object (price, catalog tags) |
| `0x220557DA` STBL | String table | Display names. Often contains the item's name and sometimes the creator's |
| `0x3C1AF1F2`, `0x3C2A8647`, `0x5B282D45` | Thumbnails | Previews to show in the UI **(verify IDs)** |
| Tuning XML types (many) | Gameplay tuning | Gameplay/tuning mod. Instance names often look like `creator:ModName_Something` |
| `0x6B20C4F3` CLIP | Animation | Poses / animations **(verify)** |
| CASP **with no new mesh**, overriding an EA instance ID | — | **Default replacement** (replaces an EA item instead of adding a new one) |

Keep these IDs in one lookup table in the code and compare them with Sims 4 Studio or s4pe on real files.

### Conflicts, in plain terms
- **Exact duplicate**: the same file twice, possibly under different names. Detect with a file hash (fast, 100% reliable).
- **Resource conflict**: two different packages contain a resource with the **same TGI key**. Only one wins, so one mod silently overrides the other. Common with default replacements and tuning mods. Harmless with some things (e.g. shared meshes from the same creator).
- **Broken / outdated after a patch**: mostly script mods. You can't detect this from the file alone. Use heuristics: the file is older than the last game patch, plus known-outdated lists, plus parsing `lastException.txt`.

The community's view is that the old conflict detectors were "only really accurate for duplicates". Better Exceptions (TwistedMexi) is the respected modern tool, and it runs inside the game. **We should not try to replace it.** Do the cheap, reliable checks (duplicates, TGI overlaps, wrong locations), and link out for in-game error analysis.

---

## 2. What already exists, and the gap

| Tool | Good at | Weak at |
|---|---|---|
| **CurseForge app** (official EA partner) | Installing and updating mods *from CurseForge*, profiles, thumbnails | CC from Patreon, TSR or Tumblr (most of a heavy CC user's folder); no organizing |
| **GameTimeDev Sims 4 Mod Manager** (Overwolf) | Thumbnails, enable/disable, filters, problems view | Closed source, Overwolf ads, limited bulk reorganizing |
| **Sims 4 Studio** | Viewing, batch-fixing and **merging** packages | It's a modding studio, not a manager. Heavy UI |
| **Better Exceptions** | Real in-game conflict and error detection | In-game only |
| **TS4 Package Conflict Detector / Sims Mod Assistant** | Duplicates and TGI conflicts | Old, clunky |

**The niche for this app:** an offline, private, **"bulk organize my 20 GB of messy CC folder safely"** tool. It sorts by creator and category, shows thumbnails, removes duplicates, merges and un-merges, and keeps an undo history. Existing tools do bits of this, but none puts organize + preview + undo first. That matches what your girlfriend asked for.

---

## 3. Feature spec (prioritized)

### MVP (v0.1): "Look at my stuff"
1. **Pick or auto-detect the Sims 4 folder.**
2. **Scan** Mods recursively and index every file into a local SQLite database: path, size, hash, mtime, extension, and a summary of the package index. The first scan can take minutes for 10k+ files, so it should be incremental (only re-scan changed files) and show a progress bar.
3. **Library view**: a grid of thumbnails and a list view. Columns: name, creator, category, size, date added, folder, status.
4. **Auto-classification** of each file: CAS (with subcategory), Build/Buy, Script mod, Tuning mod, Default replacement, Pose/Animation, Tray file in the wrong place, Archive (not extracted), Junk.
5. **Search and filters**: by text, category, creator, folder, date and size.
6. **Detail panel**: thumbnail(s), item name(s) from the STBL, resource count, full path, and "Open in Explorer".
7. **Refuse to change files while the game is running** (check for the `TS4_x64.exe` process).

### v0.2: "Fix my mess" (the core value)
8. **Creator detection** (see §4). Show a confidence level, and let her correct it. Corrections become rules ("files starting with `ts4-` are by X").
9. **Organize wizard** (the main feature):
   - Choose a folder template, e.g. `Mods/{Category}/{Creator}/`, `Mods/{Creator}/{Category}/`, or `Mods/{Category}/{Subcategory}/`.
   - **Preview as a before→after tree** before anything moves.
   - Built-in rules the user can't accidentally break:
     - `.ts4script` files are placed at most 1 folder deep.
     - A script's matching `.package` moves with it.
     - Package depth stays within the limit.
     - Tray files go to `Tray\`.
     - Archives are flagged for extraction.
   - Apply as **one undoable operation** (see §6 Safety).
10. **Duplicates finder**: exact hash duplicates → keep one. "Same item, different filename" → shown for review.
11. **Enable/disable**: move the files to a `Mods_Disabled` folder that mirrors the structure, outside Mods. Works for single files, a folder, a creator or a selection.
12. **Problems view**: scripts too deep, tray files in Mods, unextracted archives, 0-byte or corrupt packages, TGI conflicts, and scripts older than the last game patch.
13. **Clear cache** button that deletes `localthumbcache.package`. Offer it automatically after any change.

### v0.3: "Power features"
14. **Merge**: combine many small packages into one, e.g. "all of Creator X's hair". See §5. It **must be reversible**.
15. **Profiles / loadouts**: named sets of enabled content ("Legacy save", "Build mode only", "Testing"). Switching profiles = moving files between Mods and Mods_Disabled.
16. **50/50 helper** (bisect for a broken mod):
    - It disables half the mods.
    - She launches the game and answers "still broken?".
    - It repeats until one file is left.
    This is the standard community troubleshooting method and very tedious by hand, so it's a big quality-of-life win.
17. **Post-patch mode**: detect a change in `GameVersion.txt` and list the script mods that likely need updating, with their install date.
18. **Import inbox**: drop downloaded zips or files on the window → the app extracts, classifies, sorts into the right folder, and flags duplicates. This "Downloads → Mods" pipeline is where the mess comes from in the first place.
19. **Tags and notes**: her own tags ("favorite", "for Sim X", "maybe delete").
20. **lastException viewer**: show recent exceptions and which mod they mention, with a link to Better Exceptions.

### Out of scope (deliberately)
- Downloading from or updating mods on CurseForge, Patreon or TSR. That means scraping and logins, which is fragile.
- A real in-game conflict analysis. That's Better Exceptions' job.
- Editing package contents (recolors, meshes). That's Sims 4 Studio's job.

---

## 4. Creator detection (how to sort "by creator/domain")

No single field says "creator = X". Combine several signals and score them:

1. **Download source (best signal, Windows only).** Files downloaded by a browser carry a hidden NTFS stream `file:Zone.Identifier` with `HostUrl=` and `ReferrerUrl=`, e.g. `patreon.com/somecreator`, `thesimsresource.com/artists/xyz`. Windows Explorer copies this stream to files it extracts from a zip. Read it with `File.ReadAllText(path + ":Zone.Identifier")`. The **domain** (TSR, Patreon, Tumblr, CurseForge) becomes the "source", and the URL path often contains the creator. This is probably what she meant by "domain".
2. **Filename conventions.** Common patterns: `[Creator] Item.package`, `Creator_Item`, `Creator-Item`, `TSR` IDs, `creator_cc_hair_x`. Use regex rules plus a dictionary of known creators that grows as she corrects results.
3. **The folder it's already in.** If 30 files sit in `Mods/simstrouble/`, that's a strong hint for any loose file with the same prefix.
4. **Package contents.**
   - Tuning instance names (`creator:modName`).
   - STBL strings, which sometimes include the creator name.
   - For `.ts4script` files, the Python package names inside the zip.
5. **Sibling grouping.** Files extracted from the same zip at the same time are usually by the same creator.
6. **User rules.** Every manual correction can be turned into a rule ("prefix `xyz_` → Creator XYZ") and applied to everything.

Show the result as *Creator: simstrouble (92%, from filename + source URL)*. For anything below a threshold, file it under `Unknown Creator` instead of guessing.

---

## 5. Merging, done responsibly

**What she probably means:** Sims 4 Studio's "Batch → Merge Packages", which combines hundreds of small CC files into a few big ones.

**Benefits:** fewer files, a tidier folder, and a slightly faster load. The community says the speed gain is modest and unproven in TS4.

**Costs:**
- You can't remove one item from a merged file.
- Game patches sometimes require re-fixing CC, which means un-merging.
- The Sims 4 Studio team itself advises against merging for performance alone.

**Our implementation, designed to avoid those costs:**
- Merge only CAS and Build/Buy CC. **Never merge `.ts4script` files** (impossible), and by default don't merge tuning mods that update often.
- When merging, write the merged `.package` **plus a manifest** that records which original file each resource came from. Also keep the originals zipped in `SimsModManager\merge_archive\`. That way **"Unmerge" restores the exact original files**, the thing nobody else does well.
- Show TGI conflicts *before* merging, so merging can't hide an override.
- Enforce a size cap per merged file (configurable, default around 500 MB) and merge by **creator** or **category**, never "everything".
- Technically, merging = open N DBPF files → copy every resource (key and bytes, keeping compression) into a new DBPF → write. LlamaLogic.Packages can do this.

---

## 6. Safety model (non-negotiable for a tool that moves 20 GB of someone's CC)

- **Never hard-delete.** "Delete" moves files to an app-managed trash folder (or the Recycle Bin), with a "Purge" button.
- **Journal every operation**: each move, rename or merge is written to the DB as a batch *before* it runs, so you can **Undo** the whole batch. If the app crashes mid-batch, it finishes or rolls back on the next start.
- **Dry-run preview** for every bulk action.
- **Back up** the Mods folder as a zip before the first big organize. Offer this; it costs disk space.
- **Check that the game is not running** before any file change.
- Handle long paths (>260 characters) and odd Unicode filenames. CC filenames are wild.

---

## 7. How it should look

A three-pane desktop app, dark and light theme, with thumbnails everywhere: this is a very visual hobby.

```
┌───────────────────────────────────────────────────────────────────────────────┐
│ 🔍 Search CC…            [Category ▾] [Creator ▾] [Status ▾]   ⟳ Scan   ▶ Play │
├───────────────┬───────────────────────────────────────────┬───────────────────┤
│ LIBRARY       │  ┌────┐ ┌────┐ ┌────┐ ┌────┐ ┌────┐       │ ┌───────────────┐ │
│  All (12,431) │  │ 🖼 │ │ 🖼 │ │ 🖼 │ │ 🖼 │ │ 🖼 │       │ │   thumbnail   │ │
│  ▸ CAS        │  │hair│ │top │ │sofa│ │MCCC│ │lamp│       │ └───────────────┘ │
│     Hair      │  └────┘ └────┘ └────┘ └────┘ └────┘       │ Wavy Bob Hair     │
│     Tops …    │  ┌────┐ ┌────┐ ┌────┐ ┌────┐ ┌────┐       │ Creator: simsX 92%│
│  ▸ Build/Buy  │  │    │ │    │ │    │ │    │ │    │       │ Type: CAS › Hair  │
│  ▸ Script mods│  └────┘ └────┘ └────┘ └────┘ └────┘       │ Size: 4.2 MB      │
│  ▸ Tuning     │                                           │ Source: patreon   │
│ CREATORS      │                                           │ Path: Mods/CAS/…  │
│  simsX (340)  │                                           │ 3 swatches, 41 res│
│  Unknown (88) │                                           │ [Disable][Reveal] │
│ ───────────── │                                           │ [Move…] [Tags…]   │
│ ⚠ Problems 14 │                                           │                   │
│ ⧉ Duplicates 9│                                           │                   │
│ ⏸ Disabled 120│                                           │                   │
│ 📁 Profiles   │                                           │                   │
├───────────────┴───────────────────────────────────────────┴───────────────────┤
│ 12,431 files · 18.7 GB · last scan 2 min ago · game: 1.1xx · ✓ game not running│
└───────────────────────────────────────────────────────────────────────────────┘
```

Key screens:
1. **Library**, as above. Grid or list toggle, multi-select, right-click menu, and drag files onto a creator or category in the sidebar to re-tag them.
2. **Organize wizard**: template picker on the left; **before / after tree diff** on the right, with moved, renamed and conflicting entries highlighted; *Apply* button.
3. **Problems**: grouped cards ("6 script mods too deep: [Fix all]").
4. **Duplicates**: side-by-side pairs with thumbnails; "keep newest / keep in organized folder".
5. **Merge**: choose a group → show the conflict check → merge. Plus a list of merged files with **Unmerge**.
6. **History**: a timeline of operations, each with **Undo**.
7. **Settings**: paths, folder template, creator rules, theme.

Design tips: show thumbnails big (the CC itself is the content), keep text to a minimum, use pastel or "Sims-y" accent colors, and give every destructive button a preview step.

---

## 8. Tech stack recommendation

| Option | Pros | Cons |
|---|---|---|
| **C# / .NET 8+ + Avalonia UI** ✅ | **LlamaLogic.Packages** (NuGet) already reads and writes Sims 4 DBPF including compression; it's the ecosystem the Sims modding community uses (Sims 4 Studio and s4pe are .NET); fast; Avalonia runs on Windows and Mac; easy virtualized thumbnail grids | XAML learning curve |
| C# + WPF | Very mature, Windows-only (fine if she's on Windows) | No Mac |
| Tauri (Rust + React/TS) | Small binary, web UI freedom; there's `DBPF.js` for TS | You'd write or port more of the package parsing yourself |
| Electron + TS | Easiest UI if you know web | Heavy; DBPF parsing in JS is less battle-tested |

**Recommended: .NET 8 (or newer LTS) + Avalonia 11 + LlamaLogic.Packages + SQLite (Microsoft.Data.Sqlite or EF Core) + CommunityToolkit.Mvvm.** If she has a Mac, Avalonia covers that. The Mac Documents path differs, but the structure is the same.

Project layout:
```
SimsModManager.sln
├── src/Core/            ← no UI: scanning, classification, rules, operations, merge
│   ├── Scanning/        (FileScanner, PackageInspector, ScriptInspector, Hashing)
│   ├── Classification/  (ResourceTypes.cs, Classifier, CreatorDetector)
│   ├── Operations/      (OperationJournal, MovePlan, Organizer, Merger, Disabler)
│   ├── Game/            (GamePaths, GameProcessWatcher, GameVersion, ResourceCfg)
│   └── Data/            (SQLite schema, repositories)
├── src/App/             ← Avalonia UI (MVVM: Views, ViewModels)
└── tests/Core.Tests/    ← xUnit with a folder of sample .package files
```

Core data model (SQLite):
```
files(id, path, rel_path, ext, size, mtime, sha1, kind, category, subcategory,
      creator, creator_confidence, creator_source, source_domain, enabled, display_name,
      thumb_cache_path, scanned_at)
resources(file_id, type, group, instance)              -- for conflict detection
creator_rules(id, pattern, kind, creator)               -- filename regex / domain / prefix
tags(file_id, tag)
operations(id, created_at, kind, status, description)   -- journal batches
operation_steps(op_id, seq, action, from_path, to_path, status)
merges(id, merged_path, manifest_json, archive_path)
profiles(id, name), profile_files(profile_id, file_id, enabled)
```

---

## 9. Step-by-step development plan

Each phase ends with something she can actually use. Test against a **copy** of her Mods folder from day one.

### Phase 0: Setup (½ day)
1. Install the .NET SDK and the Avalonia templates (`dotnet new install Avalonia.Templates`).
2. Create the solution with `Core`, `App` and `Tests` projects; `git init`.
3. **Get a copy of her Mods folder** (or a few hundred files from it) as test data. This is essential, because real CC is messy.
4. Install Sims 4 Studio to inspect files by hand and verify the resource type IDs.

### Phase 1: Scanner & classifier, no UI (3–5 days)
1. `GamePaths`: find `Documents\Electronic Arts\The Sims 4` through the Known Folder API, so it works when Documents is redirected.
2. `FileScanner`: walk Mods, collect file info and compute a hash (xxHash or SHA-1, done in parallel).
3. `PackageInspector`: open with LlamaLogic, read **only the index** (TGI list), count resource types. Read CASP body type, STBL names and one thumbnail resource on demand.
4. `ScriptInspector`: open `.ts4script` as a ZIP and list its top-level module names.
5. `Classifier`: rules based on the counted resource types → category and subcategory.
6. Save to SQLite and make it incremental: skip files whose size and mtime haven't changed.
7. Add a console command `scan <path>` that prints a summary (counts per category, duplicates, scripts too deep). **This alone is already useful**, so show it to her.

### Phase 2: Library UI (4–6 days)
1. Main window with the 3-pane layout.
2. Virtualized thumbnail grid. Extract thumbnails to a disk cache in the background (`%LocalAppData%\SimsModManager\thumbs`).
3. Sidebar tree (categories, creators, problems) with live counts; search box; filters.
4. Detail panel with the "Reveal in Explorer" action.
5. Game-running indicator.

### Phase 3: Safe file operations (3–4 days)
1. `OperationJournal`: plan → persist → execute → mark done; rollback and undo.
2. Enable/disable through the mirrored `Mods_Disabled` folder.
3. Move to the app trash; History screen with Undo.
4. Clear `localthumbcache.package`.
5. Unit tests: crash in the middle of a batch → recovers; undo restores exact paths.

### Phase 4: Creator detection & Organize wizard (5–7 days) ← **the feature she asked for**
1. Zone.Identifier reader → source domain and URL.
2. Filename pattern extractor, plus folder-context and zip-sibling heuristics, combined with a confidence score.
3. Creator rules editor: correct one file → "apply to all similar?".
4. Folder template engine (`{Category}/{Creator}`, …) with sanitizing of invalid path characters.
5. Constraint validator (script depth, script+package pairing, max depth, tray routing).
6. Before/after tree diff view → Apply as one journaled operation.
7. Duplicates screen.

### Phase 5: Merge / Unmerge (3–5 days)
1. Group picker (by creator or category, CAS and Build/Buy only).
2. TGI conflict check inside the group.
3. Write the merged DBPF, the manifest and the zipped originals.
4. Unmerge = restore the originals from the archive, then delete the merged file (all journaled).
5. Test: merge → load the game → items show up → unmerge → identical hashes.

### Phase 6: Power features (as wanted)
Profiles → Import inbox (drag & drop zips) → 50/50 bisect helper → post-patch script check → lastException viewer → tags and notes.

### Phase 7: Polish & ship
Themes, an installer (Velopack or an MSIX/Inno Setup), auto-update via GitHub Releases, error logging, and a first-run tutorial.

**Rough total for a solo dev working evenings:** MVP plus organize in about 3–5 weeks; everything in about 2–3 months.

---

## 10. Questions to ask her before you start

1. Windows or Mac?
2. Roughly how many files / GB are in Mods? (This decides how much performance work is needed.)
3. Where does she download from: Patreon, TSR, Tumblr, CurseForge? (This decides creator detection.)
4. What folder structure does she *want*? `Category/Creator`, or `Creator/Category`? Does she want CAS split by hair, tops, etc.?
5. By "merging", does she mean **combining many packages into one file**, or **grouping files into one folder**? (People use the word for both.)
6. Which script mods does she use (MCCC, WickedWhims, UI Cheats, Better Exceptions…)? These get special "never touch / keep together" treatment.
7. What annoys her most today: finding things, broken stuff after patches, duplicates, or load times?

---

## Sources
- [Best Sims 4 Mod Managers guide (ofzenandcomputing)](https://www.ofzenandcomputing.com/best-sims-4-mod-managers-guide/)
- [GameTimeDev Sims 4 Mod Manager (Overwolf)](https://www.overwolf.com/app/gametimedev-sims_4_mod_manager)
- [Twinfinite: GameTimeDev vs Raxdiam](https://twinfinite.net/guides/best-sims-4-mod-manager-gametimedev-or-raxdiam/)
- [CurseForge for The Sims 4](https://thesims4.curseforge.com) · [CurseForge beginner's guide](https://blog.curseforge.com/a-beginners-guide-to-using-mods-on-curseforge-for-the-sims-4/)
- [TSR: The Sims 4 resource.cfg file](https://help.thesimsresource.com/article/37-the-sims-4-resource-cfg-file)
- [EA Forums: sub-folders / script depth](https://forums.ea.com/discussions/the-sims-4-mods-and-custom-content-en/re-sub-folders/9164016)
- [TSR: How to organise your CC folder without breaking your game](https://www.thesimsresource.com/content/view-post/post/30864/How%20to%20Organise%20Your%20CC%20Folder%20Without%20Breaking%20Your%20Game)
- [EA Forums: Merging mods/CC](https://forums.ea.com/discussions/the-sims-4-mods-and-custom-content-en/merging-modscc/9204689)
- [Sims 4 Studio: merging files advice](https://sims4studio.com/thread/30645/merging-files-advice)
- [Kuree/Sims4Tools wiki: DBPF format](https://github.com/Kuree/Sims4Tools/wiki/DBPF-Format)
- [LlamaLogic.Packages docs](https://llama-logic.github.io/LlamaLogic/packages/LlamaLogic.Packages.html) · [NuGet](https://www.nuget.org/packages/LlamaLogic.Packages)
- [DBPF.js (TypeScript)](https://anonhostpi.github.io/DBPF.js)
- [Better Exceptions conflict detector guide](https://thesimstree.com/en/blog/the-sims-tips/how-to-find-and-fix-mod-conflicts-in-sims-4-with-better-exceptions-conflict-detector.html)
- [Alternatives to Mod Conflict Detector (SnootySims)](https://snootysims.com/wiki/sims-4/the-sims-4-mod-conflict-detector/)
