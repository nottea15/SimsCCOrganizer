---
name: sims4-packages
description: Use before writing or changing code that reads, classifies, hashes, merges or moves Sims 4 mod files — .package (DBPF) parsing with LlamaLogic.Packages, resource type IDs, CAS/Build-Buy/script/tuning classification, creator detection, .ts4script inspection, Mods/Tray folder rules, Resource.cfg, conflicts and duplicates.
---

# Sims 4 mod files: domain knowledge for this codebase

## Folder facts
- Root: `Documents\Electronic Arts\The Sims 4\` (resolve with `Environment.GetFolderPath(SpecialFolder.MyDocuments)`, and let the user override the path). Subfolders: `Mods\`, `Tray\`, `saves\`. Files: `localthumbcache.package`, `lastException*.txt`, `GameVersion.txt`.
- `Mods\Resource.cfg` controls how deep `.package` files are scanned (default ~5 levels; it has one `PackedFile` line per depth). Never move it. Read it to get the depth limit.
- **`.ts4script` files: at most 1 folder below `Mods`.** Deeper ones are silently not loaded.
- A script mod's `.package` and `.ts4script` with the same base name must stay together.
- Tray extensions (belong in `Tray\`): `.trayitem .blueprint .bpi .householdbinary .hhi .sgi .room .rmi`.
- The game process is `TS4_x64.exe`. Don't mutate files while it runs.

## FileKind (from the extension; content checks can override)
`Package`, `Script` (.ts4script), `TrayItem`, `Archive` (.zip/.rar/.7z), `Config` (Resource.cfg), `Junk` (.txt/.html/.url/.jpg/.png/.db), `Other`.

## DBPF / .package
- Magic `DBPF`. There's a header, then an index of entries keyed by **TGI = (Type uint32, Group uint32, Instance uint64)**, then compressed resource bodies.
- Read through **LlamaLogic.Packages** (`DataBasePackedFile`). Opening is lazy: keys come from the index, and bodies are only read on `Get/GetAsync(key)`. Always dispose the file.
- **Classification needs only the keys** (counts per type). Read bodies only for:
  - the CASP body type (CAS subcategory)
  - the STBL (display name)
  - thumbnails (UI)

## Resource types (single source of truth: `Core/Packages/ResourceTypes.cs`)
| Name | Type ID | Use |
|---|---|---|
| CASP (CAS Part) | `0x034AEECB` | CAS item; its body type gives the subcategory |
| OBJD (Object Definition) | `0xC0DB5AE7` | Build/Buy object |
| COBJ (Catalog Object) | `0x319E4F1D` | Build/Buy catalog entry |
| STBL (String Table) | `0x220557DA` | Names / text |
| CAS thumbnail | `0x3C1AF1F2` | CAS thumbnail (verify) |
| Buy/Build thumbnail | `0x3C2A8647` / `0x5B282D45` | Object thumbnails (verify) |
| CLIP (animation) | `0x6B20C4F3` | Poses/animations (verify) |
| Tuning (XML) | many IDs | Gameplay tuning, so the file is a tuning mod |

**Status:** all IDs above are now confirmed against LlamaLogic.Packages 5.3.0's `ResourceType` enum and used through it in `ResourceTypes.cs`. Tuning detection = every library type whose name ends in `Tuning`, plus SimData. The **CASP body-type layout** (`CasPartReader`) and the **BodyType → subcategory map** (`BodyTypes`) are still unverified on real CC: check them on files in `tests/fixtures/private/` before trusting rare subcategories.

## Classification rules (Classifier is pure; keep it that way)
1. Has CASP → `CreateASim`, with the subcategory from the body type. Map body type values → {Hair, Top, Bottom, FullBody, Shoes, Hat, Earrings, Necklace, …, Makeup, SkinDetail, Tattoo…}. Use the most common body type if there are several.
2. Has OBJD/COBJ → `BuildBuy`, with the subcategory from catalog tags when available, else `Other`.
3. Only tuning types → `Tuning`.
4. Script file → `ScriptMod`.
5. A CASP/OBJD whose instance matches a known EA instance with no new mesh → `DefaultReplacement` (heuristic; expose its confidence).
6. Has CLIP and nothing else significant → `PoseAnimation`.
7. Mixed content → pick the dominant one by resource count and flag it `Mixed`.
8. Empty or unreadable → `Corrupt`.

## .ts4script
A ZIP of `.pyc` files. Use `ZipArchive` to **list** entry names only: they give the top-level module names, which are useful for creator detection and "keep together" grouping. **Never extract or execute the contents.**

## Creator detection signals (scored; see docs/TECHNICAL.md §3.4)
- `path + ":Zone.Identifier"` (an NTFS ADS, INI-like): the `HostUrl=` and `ReferrerUrl=` lines. A missing stream is normal; handle `FileNotFoundException` and IO errors quietly. Files Explorer extracted from a zip carry only `ReferrerUrl=<local zip path>` (no web URL): seen on every file of the owner's real CC, where whole folders had been zipped to move PCs. So the zip name and same-zip grouping are the usual clues, and a zip's creator may only spread when it clearly dominates.
- Filename regexes: `^\[(?<c>[^\]]+)\]`, `^(?<c>[A-Za-z0-9]+)[_-]`, and known prefixes. Normalize case and strip `cc`, `sims`, `ts4` noise words.
- Parent folder name (if it isn't a generic word like "hair", "cc", "new folder", "mods").
- Tuning instance names with a `creator:` prefix.
- User rules, which always win.

## Conflicts & duplicates
- **Exact duplicate:** same content hash (XxHash128 of the whole file).
- **Resource conflict:** the same TGI in ≥2 enabled packages. Report it. Some overlaps are benign, e.g. the same creator's shared meshes. Don't over-alarm: group by creator and show the severity.
  - Never count types in `ResourceTypes.IgnoredForConflicts`: string tables, and **tool metadata the game never reads**. Sims 4 Studio writes an `S4sMergedPackageManifest` (0x7FB6AD8A) with one fixed key into every merged package, so all merged CC "shares" it. When real CC shows a conflict whose only shared types are non-game resources, add the type to that list (with a regression test), don't special-case it elsewhere.

## Merge rules
- Only CAS and Build/Buy packages. Never `.ts4script`. Tuning is off by default.
- Copy resource bodies **as-is** (still compressed) where the library allows it. Keep a manifest of source file → TGIs.
- Archive the originals for an exact unmerge. Run a TGI collision check first.

## Test data
- Committed tests build synthetic packages (`TestPackageBuilder`) with chosen TGIs. Don't commit real CC; real samples live in the git-ignored `tests/fixtures/private/`.
