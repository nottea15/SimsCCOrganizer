<img src="site/favicon.svg" alt="" width="64" height="64">

# CC Organizer for The Sims 4

**Tidy up your Mods folder without breaking your game.**

CC Organizer looks inside every file in your Sims 4 `Mods` folder. It tells you what each one is (hair, tops, furniture, script mods, poses…) and who made it. Then it sorts everything into neat folders for you. It also finds duplicates and broken files, lets you switch mods off without deleting them, and can merge packages to help the game load faster.

Every change can be undone, and nothing is ever deleted for good.

> **Beta version.** CC Organizer works well, but it is still new. Before your first big organize, let the app make a backup of your Mods folder (it offers to, and it's ticked by default).

---

## Contents

- [Install](#install)
- [First start](#first-start)
- [Finding your way around](#finding-your-way-around)
- [Organizing your Mods folder](#organizing-your-mods-folder)
- [Everyday tasks](#everyday-tasks)
- [Categories and your own folders](#categories-and-your-own-folders)
- [Duplicates, problems and merging](#duplicates-problems-and-merging)
- [Undo and History](#undo-and-history)
- [How your files are kept safe](#how-your-files-are-kept-safe)
- [Questions](#questions)
- [Updating and uninstalling](#updating-and-uninstalling)
- [For developers](#for-developers)

---

## Install

**You need:** Windows 10 or 11 (64-bit) and The Sims 4. Nothing else: everything the app needs comes with the installer.

1. Go to the [Releases page](https://github.com/nottea15/SimsCCOrganizer/releases) and download the setup `.exe` of the newest version.
2. Run it. If Windows shows **"Windows protected your PC"**, click **More info**, then **Run anyway**. This appears because the app is new and not signed by a big publisher.
3. Follow the setup wizard:
   - Choose the setup language.
   - Choose where to install. The suggested folder is fine.
   - Tick **Create a desktop shortcut** if you want one.
   - Click **Install**. Windows may ask for permission, because the app is installed for everyone on the PC.
4. Leave **Launch CCOrganizer** ticked and click **Finish**.

You'll find CC Organizer in the Start menu afterwards.

## First start

1. **Close The Sims 4.** CC Organizer won't change any file while the game is running.
2. CC Organizer asks for your **Sims 4 folder**. It is usually already filled in:
   `Documents\Electronic Arts\The Sims 4`
   If yours is somewhere else, click **Browse…** and pick the folder that contains `Mods`.
3. Click **Scan my CC**. The first scan only **reads** your files; nothing is moved or changed. A large collection (a few thousand files) takes a minute or two. Later scans are much faster, because only new and changed files are read again.

When the scan is done, you see your whole collection as cards with pictures.

## Finding your way around

| Area | What it's for |
|---|---|
| **Left sidebar** | Browse by category (Create-a-Sim with Hair, Tops…; Build/Buy; Script Mods…) or by creator. Below that: **Problems**, **Duplicates**, **Disabled**, **Locked**, **Merged** and **History**. |
| **Search box** (top, or `Ctrl+K`) | Find items by name, creator or file name. |
| **Filter buttons** (Category, Creator, Source, Status) | Tick options to narrow the list, for example *Creator: simsTrouble* plus *Status: disabled*. **Source** is the website a file was downloaded from. Click **Clear** in a filter to remove it. |
| **Middle** | Your items as cards. **Group by** switches between creator, category and folder. Items without a preview picture show an icon. |
| **Right pane** | Details of the item you clicked: its name, creator (and how the app knew), category, what's inside the package, size, dates and where it is. Buttons: **Show in Explorer**, **Copy path**, **Disable / Enable** and **Delete**. |
| **Bottom bar** | File count, total size, last scan, and **Undo** for your last change. |

Select items like in Explorer: click, `Ctrl`+click to add, `Shift`+click for a range, `Ctrl+A` for everything. Right-click a card for everything you can do with the selection.

Click **Scan** (top right) after you download new CC.

## Organizing your Mods folder

Click **Organize…** (top right). The wizard has four steps, and **nothing changes until the last one**.

1. **Template: how your folders should look.**
   - **Category / Creator** (recommended): `Mods\Create-a-Sim\simsTrouble\…`
   - **Creator / Category**: one folder per creator, easy to update or remove a creator's CC.
   - **Category / Subcategory**: `Mods\Create-a-Sim\Hair\…`, ignoring creators.
   - **Category_Subcategory / Creator**: `Mods\CAS_Hair\simsTrouble\…`
   - **+ Custom pattern…**: make your own from `{Category}`, `{Cat}` (short name), `{Subcategory}` and `{Creator}`.
2. **Review creators.** Check who the app thinks made what.
   - **Confirm** the ones that are right. You can rename a creator, merge two spellings of the same name, or say "Not a creator" when a word was mistaken for a name.
   - Files with an unknown creator are listed with suggestions. Assign them, or leave them: they go into a `_Unknown Creator` folder.
   - What you decide here is remembered for next time.
3. **Preview.** See your folder **before** and **after**, side by side.
   - **Blue** rows move, **amber** rows had a name clash (they'll get "(2)" added), and **NEW** marks new folders.
   - The left column has the safety rules:
     - **Move tray files to Tray**: household and lot files belong in `Tray`, not `Mods`.
     - **Unknown creators → _Unknown Creator**
     - **Remove unneeded files (.txt, .png…) and empty folders**: readmes, preview pictures and download links go to the app's trash, and empty folders are removed. This is off unless you tick it. Files next to a script mod are always kept, because the mod may need them.
   - **Create backup first** zips your whole Mods folder before anything moves. It's recommended, especially the first time.
4. **Apply.** Everything happens in one go. When it's done, one **Undo** puts every file back exactly where it was.

Organize always follows the game's rules: script mods stay where the game can load them, and a script stays together with its matching package. Packages are never placed deeper than your game allows, and `Resource.cfg` is never moved.

**Organizing again later is safe.** Files that are already in the right place stay put, so only your new downloads move.

## Everyday tasks

**Turn a mod off without deleting it.** Right-click → **Disable**. The file moves to a `Mods_Disabled` folder next to `Mods`, which the game doesn't load. It stays in your library with a grey DISABLED badge. Right-click → **Enable** to bring it back.

**Delete something.** Right-click → **Delete (move to trash)**, press the `Delete` key, or use **Delete** in the details pane. The file goes to the app's trash, not gone for good, so Undo brings it back.

**Keep something exactly where it is.** Right-click → **Lock**. A locked file is never moved by Organize. To lock a whole folder (and everything you put in it later), set **Group by** to Folder and click **Lock folder** on its header. Only you can lock and unlock: the app never does it by itself.

**Put an item in a different category.** Right-click → **Move to category…**, then pick one or type a new name. The file moves into that category's folder the next time you organize. **Back to the detected category** undoes your choice.

**After changing mods**, the app offers to clear the game's thumbnail cache (`localthumbcache.package`). Say yes if pictures look wrong in the game: the game builds a fresh one.

## Categories and your own folders

Click **✎ Manage categories…** under the category list in the sidebar, or **Names and folders…** in the organize wizard. Each category's **⋯** button has:

- **Rename…**: change the name and the short name (used by `{Cat}`, such as `CAS`). The folder name changes with it.
- **Folder…**: give a category its own fixed folder, for example all hair into `Mods\CC Hair`, whatever the template says.
- **New subcategory…**: add your own subcategory, for example *Kitchen* under Build/Buy.
- **Reset to the built-in name and folder**
- **Delete…**: only for categories you made. Their files go back to the category the app detected.

Use **+ New category** for a category of your own, with its own colour.

Saving these changes moves nothing by itself: the next **Organize** moves the files, and one Undo reverses it.

## Duplicates, problems and merging

**Problems** (sidebar) lists things that can stop CC from working. Each kind of problem has a card that explains it and offers a fix:

- script mods placed too deep for the game to load
- damaged or empty files
- tray files sitting in `Mods`
- packages placed too deep
- archives (`.zip`, `.rar`) the game can't read
- two mods changing the same thing (conflicts)

**Fix all** shows exactly what will move before it does anything. For a conflict you can disable one of the two files, or mark it **Not a problem**.

**Duplicates** (sidebar) shows:

- **Exact copies**: the same file twice. **Keep newest** keeps one and sends the others to the trash.
- **Same item, different version**: for example an old and a new release of the same hair. You decide which to keep.

**Merging** combines many packages into one file, which helps the game load faster with big collections.

- Select packages in the library, right-click → **Merge into one package…**
- Only CC (Create-a-Sim and Build/Buy) is merged. Script mods never are.
- The originals are kept safe, so **Unmerge** (in the **Merged** page) restores them exactly.

## Undo and History

- The last change can be undone from the bottom bar: **Undo available: "…"**.
- **History** (sidebar) lists every change the app has made: organizes, disables, deletes, merges. Each one has its own **Undo**.
- If the app or your PC shuts down in the middle of a change, CC Organizer notices at the next start. It offers to **finish** the change or **roll it back**, so you never end up with half a mess.

## How your files are kept safe

- **Nothing is deleted for good.** "Delete" moves files into the app's own trash, and every change is written down before it happens, so it can be undone.
- **Nothing changes while The Sims 4 is running.** Close the game first; the top bar shows *Game not running* when you're good to go.
- **The game's rules are always kept:** script mods stay at most one folder deep, a script stays with its package, packages stay within the depth the game allows, tray files go to `Tray`, and `Resource.cfg` stays where it is.
- **Script mods are never opened or run.** The app only reads the list of what's inside them.
- **Optional backups:** the organize wizard can zip your whole Mods folder first.

The app keeps its own data (the library index, backups, trash, preview pictures and logs) in:
`%LocalAppData%\SimsModManager`
Paste that into the Explorer address bar to open it.

## Questions

**Will this break my game or my saves?**
CC Organizer only works inside `Mods` (and moves tray files to `Tray`). It never touches your saves. It follows the folder rules the game needs to load mods, and every change can be undone.

**Some files ended up in `_Unknown Creator`. Why?**
The app only uses a creator name when it's confident. Open **Organize…**, go to **Review creators**, and assign those files. Next time you organize, they move to the right creator's folder.

**An item is in the wrong category.**
Right-click it → **Move to category…** and pick the right one.

**Where are the files I deleted?**
In the app's trash, in `%LocalAppData%\SimsModManager\trash`. The easiest way to get one back is **Undo** in **History**.

**The game says a script mod isn't working after I moved files myself.**
Click **Scan**, then open **Problems**. If the script ended up too deep, **Fix all** moves it back to where the game can load it.

**Do I need to keep the app running?**
No. It's only needed while you sort your CC. The game doesn't need it at all.

## Updating and uninstalling

**Update:** download the newest setup `.exe` from the [Releases page](https://github.com/nottea15/SimsCCOrganizer/releases) and run it. It installs over the old version, and your library, categories, creators, history and trash are kept.

**Uninstall:** Windows **Settings → Apps → Installed apps → CCOrganizer → Uninstall**. Your Mods folder is not touched. The app's own data stays in `%LocalAppData%\SimsModManager`; delete that folder too if you want it all gone. That includes the app's trash and backups, so check you don't need anything in there first.

---

## For developers

CC Organizer is written in C# on .NET 10, with [Avalonia](https://avaloniaui.net/) for the UI. It uses CommunityToolkit.Mvvm, LlamaLogic.Packages to read `.package` files, and SQLite with Dapper.

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). To build, test and run from source:

```powershell
git clone https://github.com/nottea15/SimsCCOrganizer.git
cd SimsCCOrganizer
dotnet build
dotnet test
dotnet run --project src/SimsModManager.App
```

**Never point a development build at your real Sims 4 folder.** Create a fake one filled with synthetic CC instead, then choose its `The Sims 4` folder at first start (`reset` recreates it later):

```powershell
dotnet run --project tools/SimsModManager.SandboxGen -- create C:\Temp\SimsSandbox
```

**Releasing:** set `<Version>` in `Directory.Build.props`, then push a matching tag (`git tag v0.3.0`, `git push origin v0.3.0`). GitHub Actions builds, tests, publishes the app, compiles the installer from `installer/CCOrganizer.iss` and creates a **draft** release with `CCOrganizer-Setup.exe` and its SHA-256 checksum. Test the setup, then publish the draft on GitHub. Notes come from `docs/release-notes/<version>.md` if that file exists.

| Folder | Contents |
|---|---|
| `src/SimsModManager.Core` | Scanning, classification, creator detection, the organize planner, the undo journal and the SQLite index (no UI) |
| `src/SimsModManager.App` | The Avalonia desktop app |
| `tools/` | `ScanCli` (headless scans and dry runs) and `SandboxGen` (fake Sims 4 folders) |
| `tests/` | xUnit tests for Core, and headless UI tests for the app |
| `docs/`, `design/` | [Technical description](docs/TECHNICAL.md), [development plan](docs/DEVELOPMENT_PLAN.md), research notes and UI mockups |

The repository contains no real CC, because other creators' work is copyrighted. The tests build synthetic packages in code.

CC Organizer is free and open source under the [MIT License](LICENSE). It is built on open-source components listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Releases are signed as described in the [code signing policy](CODE_SIGNING_POLICY.md).

---

*CC Organizer is a fan-made tool. It is not affiliated with or endorsed by Electronic Arts or Maxis. The Sims is a trademark of Electronic Arts Inc.*
