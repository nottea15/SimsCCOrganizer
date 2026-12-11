# Plan: respecting the user's own sorting, custom categories, flat prefixed template

Status: E (flat template) done 2026-12-10; A (lock folders and files) built 2026-12-10 from design/keep-in-place.html v2; C, D and F planned together 2026-12-11 (one category model), designed in design/categories.html (approved); C (rename categories), F (a category's own folder) and D (your own categories) built 2026-12-11; B not started. Nothing here is in `DEVELOPMENT_PLAN.md` yet; once approved it becomes its own
phase (8½), before Phase 9's power features. Every new screen or interaction gets a design page first.

## The problem
Some people have already sorted part of their Mods folder by hand, or keep some mods in a special place on purpose
(a mod's own folder layout, a "Testing" folder, a favourite set). Today Organize is all-or-nothing: it plans a new
home for every enabled file. They want to sort only what they haven't sorted yet, without losing their work.

## Feature A: Lock folders and files (was "Keep in place")
The owner's level 1. The single most important part: without it the other features don't solve the problem.

**What it means.** A pinned folder or file is never moved by Organize. That includes everything inside a pinned
folder, and the folder itself is never tidied away. Nothing else is moved *into* a pinned folder either (open
question 1: answered below, files *may* be put into a pinned folder). Pins are about Organize only: Disable, Delete, Merge and the Problems fixes still work on pinned
files, because the user asks for those one file at a time.

**Core**
- Migration `0007_Pins.sql`: `pins(library_id, relative_path, is_folder, created_at)`, with paths relative to the
  Sims 4 root, as the index stores them. `PinRepository` (add, remove, list).
- Pins follow the app's own moves: Disable/Enable and Organize update a pinned file's path in the same transaction
  as the index. If a file was moved outside the app, its pin is reported as "missing" (shown, never silently
  dropped).
- `OrganizeItem.IsPinned`, computed from the pins (a folder pin covers its subtree, case-insensitive).
- `OrganizePlanner`: a pinned file stays (`MoveReason.Pinned` for the preview). A script pair counts as pinned if
  either half is. Pinned folders are left out of "emptied folder" removal, and no file is sent into one.
- `PlanValidator`: a new rule, `PlanRule.PinnedTouched`, for any move out of or into a pinned path. As with every
  rule, it shares no code with the planner.
- Tests: rule-by-rule planner tests; the 300 random libraries get random pins and assert that no pinned path is
  touched and that the second plan is still empty.
- A pinned script that is too deep to load stays pinned. The Problems page keeps reporting it, with
  "This folder is kept in place" next to the fix.

**App**
- Library: "Keep in place" / "Stop keeping in place" in the card menu and on Folder-grouped headers (which pins the
  folder); a small lock badge on cards; a "Kept in place" row under Status in the sidebar.
- Organize preview: pinned folders get a lock in both trees and say "kept"; a summary tile "N kept in place"; a
  per-row "Keep here" toggle in the Before tree, so the user can pin from where they see the problem.
- First organize: if the Mods folder already has folders that look hand-sorted (open question 3), a callout at the
  top of the wizard: "You already have 12 folders. Keep them as they are?" [Keep all] [Choose…] [Organize everything].

**Effort:** ~3–4 evenings. **Risk:** low. It only removes moves from a plan, and the validator checks that it did.

## Feature B: "Only what isn't sorted yet" (an organize scope), my suggestion
A cheaper answer to the same wish, and it pairs well with pins. A choice in the wizard's Template step:
- **Everything** (today's behaviour)
- **Only loose files**: files directly in `Mods\` or in a folder the app created (`_Unknown Creator`, …)
- **Only new files**: added since the last organize (the scan already records "added")

It's a filter on `OrganizeItem`s before planning, so the planner and validator need no change. **Effort:** ~1
evening.

## Features C, D and F: one category model
Three wishes that all answer "where does a category live and what is it called":
- **C, rename categories and subcategories** ("Create-a-Sim" → "CAS").
- **D, custom categories and subcategories** ("Long hair" under Hair, "Cozy Kitchen" of my own).
- **F, use my own folder for a category** ("my `Mods\CC Hair` is the Hair folder"; was "Learn from the user's
  folders" under Other ideas).

Built one by one, they would each patch `FolderNames`, the planner and the sidebar in their own way and step on each
other. So they share **one model, one table and one editing screen**, built in C and extended by F and D. Nothing in
F or D changes what C built; each only fills in more of it.

### The shared model
- **`CategoryCatalog`** (Core, pure): every category the library knows, built-in and custom, each with:
  - a **key**: `Builtin(Category, CasSubcategory?)` or `Custom(id)`. Everything refers to categories by key, never
    by name, so a rename (C) never breaks an assignment (D) or a folder (F);
  - a **name** (UI label, and the on-disk folder name after `FolderNameSanitizer`) and a **short name** (for
    `{Cat}`), today's defaults unless the user changed them;
  - a **parent** (subcategories: built-in Hair under Create-a-Sim, or custom "Long hair" under Hair's parent);
  - a **colour** (built-ins keep theirs; custom top-level categories pick a swatch; subcategories show their
    parent's, as Hair does today);
  - an optional **own folder** (F).
  `FolderNames` stays as the list of defaults; the catalog is what everything reads.
- **Effective category** of a file = its assignment (D) if it has one, otherwise what the classifier detected. The
  detected classification itself never changes. The library (grouping, sidebar, filters, cards) and Organize both
  use the effective category, so they always agree.
- **Where Organize puts a file**, in this order (the one rule that keeps all features apart):
  1. Locked (A) → stays. Nothing below can move it.
  2. The fixed rules → as today: scripts that load stay, tray files go to `Tray`, Resource.cfg, junk and damaged
     files stay.
  3. Effective category (D or detected) → if it, or its parent, has an **own folder** (F), the file goes there
     (the subcategory's folder wins over the category's).
  4. Otherwise → the template, rendered with the catalog's **names** (C).
- `FolderValues` changes from enums to the resolved names, and `OrganizeItem.FromLibrary` resolves them through the
  catalog. The planner keeps not knowing where names come from; the validator needs no new rule (depth, Tray and
  "inside Mods" already cover everything F can do wrong).

### Data (two migrations, neither edits the other)
- `0008_Categories.sql` (with C): `categories(id, library_id, builtin_key NULL, parent_id NULL, name, short_name NULL,
  color NULL, folder NULL, created_utc)`. A row with `builtin_key` (e.g. `CreateASim` or `CreateASim/Hair`) overrides
  a built-in; a row without one is a custom category (D). `folder` is F's own folder, relative to Mods. Unique per
  library: `builtin_key`, and the name among siblings (case-insensitive). C creates the full table so F and D only
  start writing columns that are already there.
- `0009_CategoryAssignments.sql` (with D): `category_assignments(file_id PK → files ON DELETE CASCADE, category_id →
  categories ON DELETE CASCADE)`. By exact file (owner's answer 2), so it follows the app's own moves and
  disable/enable, like file locks.
- Per library, like locks: names and folders describe one Mods folder.

### One editing screen: "Categories"
Opened from a pencil on the sidebar's category rows, "Manage categories…" under Categories, and "Folder names…" in the
wizard's Template column (changes show in the preview at once). One list of all categories with their
subcategories; per row: name, short name, colour (customs), folder ("Template decides" or `Mods\CC Hair`, with
"Choose folder…") and "Reset to default" / "Delete" (customs). C ships the names; F adds the folder column; D adds
"+ New category" and the swatches. Each later feature adds columns to this screen instead of a screen of its own.

### Feature C: rename (built first; ~2–3 evenings)
- Catalog, `0008`, repository, the Categories screen with names and short names.
- Checks when saving (the same for built-in and custom names, so D inherits them): sanitized name not empty, not
  "Tray", unique among its siblings, both full and short name (so `{Cat}_{Subcategory}` can't give two categories
  the same `CAS_Hair` folder).
- Notice in the screen: "Files already organized under “Create-a-Sim” move to “CAS” next time you organize." The
  next plan moves them and the preview shows it. A category with its own folder (F) isn't affected by renaming.
- Tests: catalog resolution (pure), the planner with renamed names, random libraries with random renames.

### Feature F: a category's own folder (second; ~2 evenings)
- Set it in the Categories screen, or from a Folder-grouped header in the library: "Use as category folder…" (pick
  the category). Manual only, like locks (owner's answer 3): no guessing from folder names.
- Files of that category go **into** the folder; creator folders inside it follow the template (`CC Hair\simsTrouble`
  when the template has `{Creator}`), cut to the Resource.cfg depth like everything else. Files already in that
  folder stay (organizing twice still changes nothing).
- Refused when saving: Mods itself, anything in Tray or Mods_Disabled, a folder another category already uses (a
  subcategory inside its parent's folder is fine: CAS → `CC`, Hair → `CC\Hair`), Script Mods (scripts that load
  already stay where they are), and a folder deeper than Resource.cfg allows.
- With locks (A): a folder may be both locked and a category's folder. Then what is in it stays, and new files of
  that category still go in (A allows moves into a locked folder). That is exactly "my Hair folder, keep it, add to
  it".
- If the folder disappears, Organize simply creates it again (it's a destination, not something to protect).
- Tests: planner with own folders (category, subcategory, nested, too deep, with locks), random libraries with
  random own folders.

### Feature D: custom categories (last; ~4 evenings)
- "+ New category" in the Categories screen: name, short name, and a parent (none = a top-level category with a swatch;
  a built-in or custom category = a subcategory of it, one level only, like Hair under Create-a-Sim).
- Assigning: select cards → "Move to category…" (a picker like the creator picker: type to filter,
  "+ New category “…”"). Assigning changes no file; the files move at the next Organize. A locked file can be
  assigned but stays put, and the picker says so.
- Assignments go to a merged file only when every original shared one; unmerging gives the originals theirs back
  only if their rows still have them (by id, so yes for the app's own unmerge).
- Deleting a custom category: its files go back to their detected category (confirm box with the count); its own
  folder (F) goes with it.
- Optional: "Organize these 6 files now" after assigning needs Feature B's scope filter; without B, no button.
- Tests: assignment resolution, the planner with custom categories (own folders too), delete and rename
  round-trips, random libraries with random assignments.

### How they don't conflict
| Pair | What happens |
|---|---|
| C rename + F own folder | The folder wins; the rename only changes the UI label for that category. |
| C rename + D assignment | Assignments point at keys, so renaming never loses one. |
| D custom + F own folder | A custom category can have its own folder like any other. |
| C/D/F + A lock | Locked always wins: nothing in C, D or F moves a locked file. |
| C/D + flat template `{Cat}_{Subcategory}` | Short names are unique per level, so two categories never share a folder. |
| F + Resource.cfg | Too-deep folders are refused when saving; the validator still guards if the cfg changes later. |
| D + Duplicates / Problems / Merge | Unaffected: they work on files, not categories. |

## Feature E: flat prefixed template (`CAS_Hair`)
The owner's second request: subcategories on the same level as categories, marked with a prefix.
- It almost works already as a custom pattern: `{Category}_{Subcategory}` parses. The gap is rendering: Build/Buy
  has no subcategory yet, so its files would get `Build-Buy_`. **Fix:** words *attached* to a token with no value
  are dropped together with it (`Build-Buy_` → `Build-Buy`), and a level that ends up empty is left out as today.
  This is a pure change in `FolderTemplate.Render`, with tests (and the random-library tests get templates like
  this one).
- A fourth built-in card, **"Category_Subcategory (flat)"**: `Mods/{Category}_{Subcategory}/{Creator}/` (open
  question 4: with or without the creator level).
- Prefix names (open question 5): the on-disk names are `Create-a-Sim`, `Build-Buy`… To get `CAS_Hair`, add a short
  form per category (`CAS`, `BB`, `Script`, `Tuning`, `Poses`, `Other`), used by a new token `{Cat}`, or simply by
  Feature C's renames.
- Bonus: fewer levels means more room under Resource.cfg's depth limit.

**Effort:** ~1 evening (plus ½ for short names).

## Suggested order
1. **E** flat template: done.
2. **A** lock folders and files: done.
3. **B** organize scope: cheap, independent of C/D/F; D's "Organize these files now" uses it.
4. **C** rename: builds the shared catalog, table and Categories screen.
5. **F** own folders: one more column in the same table and screen, plus one planner step.
6. **D** custom categories, the biggest one, on top of all of the above.

One design page covers the whole Categories screen (C + F + D) up front, so the later features fill in a screen
that was planned for them; each feature then gets its own smaller design page for what it adds elsewhere (the card
menu picker, the folder header action). Each step: design → approval → Core with tests → UI → snapshots →
docs/TECHNICAL.md → review.

## Other ideas (not planned, for later)
- **Suggest own folders:** if a folder name matches a category ("Hair", "CC Hair", "Furniture"), offer F's "Use as
  category folder" for it. Left out for now: the owner prefers marking folders themselves (answer 3).
- **Destination rules:** "everything by Peacemaker goes to `Mods\Furniture\Peacemaker`": per-creator overrides of
  the template (F covers the per-category half).
- **Per-run exclusions:** a "Not this time" toggle in the preview that skips a file once without locking it.

## Open questions for the owner
1. May Organize put *other* files into a pinned folder (e.g. your own `CAS\Hair` folder pinned, and the template
   also wants to put hair there), or does pinned mean "don't touch at all"? (Plan assumes: don't touch.)
2. Custom-category assignments by file name (survive moves; two files with the same name share it), or by
   the exact file?
3. What counts as "looks hand-sorted" for the first-organize callout: any folder not created by the app, or only
   folders the user names?
4. The flat template: `CAS_Hair/{Creator}` below it, or files directly in `CAS_Hair`?
5. `CAS_Hair` with short prefixes, or `Create-a-Sim_Hair` with today's names?

## Owner's answers (2026-12-10)
1. **Pinned folders may receive files.** Pinned means "never move what is in it, and never remove the folder"; Organize
   may still put other files into it when the template points there. `PlanRule.PinnedTouched` therefore covers moves
   *out of* a pinned path (and removing a pinned folder), not moves into one.
2. **Custom-category assignments are per exact file** (by file id, carried along by the app's own moves), not by
   file name.
3. **No "looks hand-sorted" detection.** The user marks folders themselves; the first-organize callout is dropped.
4. **The flat template has creator folders:** `Mods/{Cat}_{Subcategory}/{Creator}/`.
5. **Short prefixes for now** (`CAS_Hair`), through a `{Cat}` token with short names (CAS, BB, Script, Tuning,
   Poses, Other). Renaming them comes with Feature C.

## Open questions for C, D and F (the plan assumes the first answer)
1. One name per category for both the library's label and the folder (rename "Create-a-Sim" → "CAS" changes
   both), or separate label and folder names?
2. A category's own folder: creator folders inside it when the template has `{Creator}` (`CC Hair\simsTrouble`),
   or all files straight in it?
3. Custom subcategories one level deep (Hair → "Long hair"), or deeper?
4. Design the whole Categories screen (C + F + D) once, up front, then build it in three steps?

## Owner's answers for C, D and F (2026-12-11)
1. **One name for both.** Renaming a category changes its label in the library and its folder name on disk.
2. **Creator subfolders inside a category's own folder** when the template has `{Creator}` (`CC Hair\simsTrouble`).
3. **Custom subcategories work like the built-in ones:** one level under a category (built-in or custom, Build/Buy
   included), rendered by `{Subcategory}`, and they can be renamed and given their own folder like Hair. Like the
   built-in subcategories, they show the parent's colour (no swatch of their own).
4. Not answered yet (one design page for the whole Categories screen up front).
