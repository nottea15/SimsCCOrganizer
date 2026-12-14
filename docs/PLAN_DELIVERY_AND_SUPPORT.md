# Plan: Delivery, in-app updates and support

Status: proposal for the owner (2026-12-12). Nothing here is built yet.

This plan builds on `docs/PLAN_PACKAGING.md` and **replaces its Velopack parts** (sections 2, 2.6, 2.7 and the Velopack steps in 7 and 8): the owner chose **Inno Setup** on 2026-12-11, and Velopack was removed from the app. Its other sections still apply: publish settings, version numbers, signing options, README and screenshots, licence, disclaimer and first-run messaging.

Items marked **(check)** come from memory and must be checked against the current docs or site rules before relying on them.

The goal: an average Sims player, who has never used GitHub, can
1. **find** the app,
2. **install** it without fear,
3. **learn** it in five minutes,
4. **get new versions** without hunting for them, and
5. **get help** when something goes wrong.

---

## 1. Where we start

- The installer is an Inno Setup script made with the Inno wizard. It sits at `artifacts/releases/CCOrganizer-Inno-Setup.iss`, and **`artifacts/` is git-ignored**, so the script isn't saved anywhere. It:
  - installs for all users into Program Files (`{autopf}`), so it needs admin
  - offers English and Ukrainian setup languages and an optional desktop icon
  - launches the app after installing
  - produces a file named `setup.exe`
- `README.md` is a user guide written for players who install with the setup `.exe`.
- The app writes a daily log to `%LocalAppData%\SimsModManager\logs` and logs unhandled exceptions. It has no About box, no Help menu and no update check.
- The index DB refuses to open if a newer app version wrote it (`Migrations`: "Update the app."). So going back to an older version never mangles data, but it does need a way out (see 3.6).
- No `LICENSE`, no `.github/`, no CI, no app icon (still `avalonia-logo.ico`). (All four done since, by 2026-12-14.)

## 2. Can updates be "live"?

**Truly live updates, swapping code while the app runs, are not possible for a .NET desktop app, and we don't want them.** The app moves people's files, so new code should only start from a clean launch.

What we can do, and what users experience as "it updates itself":

| Kind | What the user sees | How |
|---|---|---|
| **App updates** (new features, fixes) | A quiet notice: "Version 0.3.0 is ready · What's new · Update". One click; the app closes, updates in ~15 s without any wizard, and opens again. | The app downloads the new setup `.exe` and runs it silently (section 3). |
| **Data updates** (later, optional) | Nothing: detection simply gets better | The app fetches a small rules file, such as known creator prefixes or known default-replacement IDs. It is data only, never code (section 4). |

Inno Setup has no built-in updater (unlike Velopack): no delta downloads, and each update is the full installer (≈ 60–90 MB self-contained). That's acceptable for an app that updates every few weeks.

## 3. In-app updates with Inno Setup

### 3.1 Installer changes (do these before the first public release; they're hard to change later)

1. **Move the script into the repo:** `installer/CCOrganizer.iss`, with paths relative to the script (`#define PublishDir "..\artifacts\publish"`), so CI can build it. Keep the `AppId` GUID **forever**: Inno uses it to recognise an existing install, so changing it makes Windows list two separate apps.
2. **Install per user by default:**
   - `PrivilegesRequired=lowest` plus `PrivilegesRequiredOverridesAllowed=dialog`.
   - The installer asks "Install for me only (recommended)" or "for all users". `{autopf}` then resolves to `%LocalAppData%\Programs\CC Organizer` for a per-user install.
   - **Why:** a per-user install needs no admin, so every later update installs silently with no Windows permission prompt. An all-users install would show the UAC prompt on every update.
   - Inno re-uses the earlier choice on an update (`UsePreviousPrivileges`, default yes) **(check)**.
3. **Give the setup a name without the version:** `OutputBaseFilename=CCOrganizer-Setup`. Then this link always gives the newest version, which makes it the one link to share everywhere:
   `https://github.com/nottea15/SimsCCOrganizer/releases/latest/download/CCOrganizer-Setup.exe`
4. **Keep the app from being replaced while it runs:**
   - The app creates a named mutex at start (`Local\CCOrganizer.Running`); the script sets `AppMutex=CCOrganizer.Running`.
   - Add `CloseApplications=yes` so a manual install asks to close a running copy.
5. **Reopen the app after a silent update:** add a second `[Run]` entry that runs only when setup was started with `/UPDATE=1`, through a `Check:` function that reads `{param:UPDATE}`. The normal "Launch CCOrganizer" entry keeps `skipifsilent`.
6. Set the version from the build: `#define MyAppVersion GetVersionNumbersString(...)`, or pass `/DMyAppVersion=…` from CI, so `Directory.Build.props` stays the single source.
7. **The uninstaller keeps user data:** Inno only removes what it installed, so `%LocalAppData%\SimsModManager` (index, backups, trash) stays. Add a final uninstaller message saying where that folder is **(check: `[Messages]` / `UninstalledAll`)**.

### 3.2 The update feed

Each GitHub release carries three assets:
- `CCOrganizer-Setup.exe`
- `CCOrganizer-Setup.exe.sha256`
- `update.json`:

```json
{
  "version": "0.3.0",
  "channel": "stable",
  "published": "2027-01-15",
  "setupUrl": "https://github.com/nottea15/SimsCCOrganizer/releases/download/v0.3.0/CCOrganizer-Setup.exe",
  "sha256": "…",
  "size": 74120000,
  "notesUrl": "https://github.com/nottea15/SimsCCOrganizer/releases/tag/v0.3.0",
  "notes": ["Remove readmes and empty folders while organizing", "Fixed: …"],
  "minimumVersion": "0.2.0"
}
```

- The app reads `https://github.com/nottea15/SimsCCOrganizer/releases/latest/download/update.json`. That is a plain file download: no GitHub API and no rate limit **(check: the API allows 60 unauthenticated calls per hour per IP)**.
- `releases/latest` skips pre-releases. A beta channel (later) reads the GitHub API's release list instead and picks the newest one marked pre-release.
- `minimumVersion` lets a release say "too old to update in place": the app then offers the download page instead. It's a safety valve, hopefully never used.
- CI writes `update.json` and the checksum (section 6), so they can't be wrong by hand.

### 3.3 In the app (App project, MVVM and DI; Core stays free of it)

- **`IUpdateService`:**
  - `CheckAsync(ct)` returns the newest release, or nothing.
  - `DownloadAsync(release, IProgress<double>, ct)` returns a verified setup path.
  - `LaunchInstallerAndExit(path)`.
  - Built on `HttpClient` (already in .NET, no new package).
- **When it checks:**
  - 10 s after start, in the background, at most once a day. The last check time is saved in settings.
  - Also from **Help → Check for updates**.
  - Errors (offline, GitHub down) are only logged; the user never sees a failed check unless they asked for it.
  - Setting: **"Check for updates automatically"**, on by default. This is the **only network call** the app makes; say so in the README and the About box.
- **What the user sees:**
  - A status-bar pill "Update available: 0.3.0", next to the Undo pill.
  - Clicking it shows the notes, a size, and the buttons **Update now**, **When I close the app** and **Skip this version**.
  - It never interrupts, and never updates without a click.
- **Download:**
  - Goes to `%LocalAppData%\SimsModManager\updates\`, with progress shown in the pill.
  - After the download, check the size and SHA-256 against `update.json`.
  - Once signed (section 5), also check the Authenticode signature and publisher.
  - Delete files left over from earlier updates.
  - It only ever downloads from `https://github.com/nottea15/SimsCCOrganizer/releases/download/` (hard-coded prefix check), never from a URL just because the feed says so.
- **Install:**
  - Refuse while a journal batch is running, recovering or waiting for Resume or Roll back: "Finish or undo the current change first." The journal would survive a restart, but there's no reason to test that on users.
  - The game may be running: updating the app doesn't touch Mods.
  - Start `CCOrganizer-Setup.exe /SILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE=1`. `/SILENT` shows a small progress window, which is reassuring; `/VERYSILENT` would show nothing.
  - Then shut down normally, which disposes the DB connection.
  - **When I close the app** does the same from the shutdown path.
- **After the update:** on the first start of a new version, show a one-time **What's new** card from the bundled release notes. The version just installed is saved in settings.
- **Tests:**
  - The ViewModel state machine (idle → available → downloading → ready → error), with a fake `IUpdateService`.
  - Feed parsing, including bad JSON, a wrong hash, a lower version and `minimumVersion`.
  - The URL prefix check.
  - No network in tests.

### 3.4 Before a migration runs, keep a copy

The first start of a version that adds a migration copies `index.db` to `index.db.before-<old version>` (keep the last 2). A migration is one transaction and can't half-fail, but this lets a user go back to the older version with their old index.

### 3.5 Version numbers

- SemVer, as in PLAN_PACKAGING 1.2: `0.x` betas until the owner calls it 1.0.
- Compare versions with a small SemVer comparer (pre-release labels sort lower), with tests.

### 3.6 Going back to an older version

There's no in-app downgrade. Instead:
1. Download an older `CCOrganizer-Setup.exe` from Releases and install it over the newer one.
2. If the index was migrated, the older app says "Update the app" (it refuses the newer DB). The user then renames `index.db.before-<version>` back (FAQ step).
3. A better option later: the error screen offers "Start with a fresh index (rescan)". A rescan rebuilds the library; locks, categories and creator rules live in the same DB, so offer the backup copy first.

### 3.7 Doing it manually still works

Downloading the newest setup and running it is always a valid update path: the installer detects the existing install via `AppId`. The README already describes this.

## 4. Data updates without a new version (optional, after 1.0)

Some detection knowledge changes faster than the app:
- creator name prefixes
- known creator websites
- known default-replacement instance IDs
- body-type maps for new game packs

These could come as `rules.json`, a release asset or a file in the repo's `data/` folder, fetched with the update check.

Rules:
- Data only: lists and maps, validated against a schema. Never code, never paths or file actions.
- It adds to or corrects the built-in tables; the user's own rules always win.
- If it's malformed, ignore it and keep the last good copy.

Only worth it once real users report misdetections that a data change would fix. Park it until then.

## 5. Trust: the SmartScreen warning and antivirus

An average user who sees **"Windows protected your PC"** often stops there. Signing matters more for reach than any feature.

- **0.x betas:** unsigned. The README already explains More info → Run anyway. Publish SHA-256 checksums with each release.
- **Before a wide public launch:** sign `CCOrganizer.exe` and `CCOrganizer-Setup.exe` (Inno can call `signtool` through `SignTool=` during compile, which also signs the uninstaller). Options are in PLAN_PACKAGING section 3:
  - Azure Artifact Signing (Trusted Signing), about $10 a month; individual eligibility depends on country **(check)**.
  - SignPath Foundation, free, but needs an OSI open-source licence **(check)**.
- **Antivirus false positives** happen with new, unsigned installers. Submit the setup to Microsoft's false-positive form when a release is flagged, and add an FAQ entry.
- **Inno Setup's licence:** recent Inno Setup versions are free for non-commercial use, and commercial use needs a paid licence **(check the current terms)**. The wizard's script header says "Non-commercial use only". A free hobby app fits; re-check before adding paid features, or donations that could count as commercial.

## 6. Release pipeline (GitHub Actions)

**Built (2026-12-14):** `.github/workflows/ci.yml` is step 1 (build, test, format on every push and PR, on `windows-2025`). `.github/workflows/release.yml` runs steps 2.1, 2.2, the checksum from 2.4, and 2.5, plus `dotnet build` and `dotnet test`. Not yet: signing (2.3) and `update.json` (waits for the in-app updater, section 3). The installer script is in the repo with relative paths (3.1 step 1 and the CI half of step 6 are done).

**Owner's choice (2026-12-14): release automatically.** Step 3 below is replaced: merging a `<Version>` bump to `master` builds, tests and publishes the release with no click (the tag is created by the release). A version that already has a release is skipped. To get the old manual check back without a code change, add required reviewers to the `release` environment (Settings → Environments); the publish job then waits for approval. "Run workflow" with *publish* unticked still makes a draft only. Because the site links to `releases/latest`, 0.x betas are published as normal (latest) releases; a SemVer label marks a pre-release only from 1.0.

`.github/workflows/release.yml`, running on `windows-latest`:

1. **On every push and pull request:**
   - `dotnet build` with 0 warnings
   - `dotnet test`
   - `dotnet format --verify-no-changes`
2. **On a tag `v*`, in addition:**
   1. Publish into a clean folder: `dotnet publish src/SimsModManager.App -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -o artifacts/publish`. A clean folder avoids the stale `Velopack.dll` problem.
   2. Compile the installer: `iscc /DMyAppVersion=<tag> installer/CCOrganizer.iss`. Inno Setup is preinstalled on GitHub's Windows runners **(check; otherwise `choco install innosetup`)**.
   3. Sign (once available).
   4. Write `CCOrganizer-Setup.exe.sha256` and `update.json`. The notes come from `docs/release-notes/<version>.md`.
   5. Create a **draft** release with the three assets and the release notes. A `-beta` tag is marked pre-release.
3. **The owner tests and publishes.** The owner downloads the draft setup and:
   - installs it on a clean Windows Sandbox
   - updates from the previous version through the app
   - uninstalls and checks the data folder survives
   - then clicks Publish.

   Publishing is what makes `releases/latest/download/update.json` point at it, so nobody gets an untested version.

Extend the per-version checklist in PLAN_PACKAGING section 8 with:
- "previous version's in-app update installs it silently and reopens"
- "`update.json` hash matches"
- "What's new shows once"

## 7. Delivery: how players find it and get started

### 7.1 One home, one link

- **A landing page on GitHub Pages:** `https://nottea15.github.io/SimsCCOrganizer/`, built from a `site/` folder with its own Pages workflow. GitHub's repo page confuses non-developers, so this is **higher priority than PLAN_PACKAGING 5.3 suggested**: it's what gets shared.
  - **Built:** `site/index.html` + `styles.css`, deployed by `.github/workflows/pages.yml` (one-time: Settings → Pages → Source: GitHub Actions).
  - **Screenshots** in `site/images/` are the real app, rendered headless on a sample library of invented creators and synthetic packages (no one's CC). To refresh them after a UI change: `dotnet test tests/SimsModManager.App.Tests --filter SiteScreenshots -e SMM_SITE_SHOTS=<folder>`, then copy the PNGs you want into `site/images/`.
  - Above the fold: name, one-line pitch, a **Download for Windows** button (the stable link from 3.1), "Free · Windows 10/11 · Nothing is ever deleted".
  - A 30-second looping video: scan → organize preview → apply → undo, recorded on the SandboxGen folder, never real CC.
  - "3 steps": install, choose your Sims 4 folder, click Organize.
  - Screenshots, the safety promises, the FAQ, and links to the **User guide**, **Report a problem** and **Release notes**.
  - The fan-made disclaimer (PLAN_PACKAGING 5.6).
  - Page title and description use the words players search for: "Sims 4 CC organizer", "Sims 4 mod manager", "sort Sims 4 mods folder".
- **The user guide:** today it's `README.md`. Later, the site gets a `guide` page with the same text plus screenshots, and the README links to it. One source: generate the page from the README, or keep the guide on the site and the README short. Decide when the site exists.

### 7.2 Where Simmers look (check each community's self-promotion rules before posting)

| Place | What to post |
|---|---|
| Reddit: r/thesims, r/Sims4, r/TheSimsBuilding, CC-focused subs **(check names and rules)** | A short video and "I made a free tool that sorts your Mods folder and never deletes anything". Answer comments for the first days. |
| Tumblr (the CC community's home: #ts4cc, #sims 4 cc) | A post with screenshots; ask CC creators who blog about mod organizing to reblog. |
| ModTheSims (it has a section for tools and utilities) **(check the upload rules for third-party tools)** | A listing with a download link and screenshots. |
| YouTube | Contact creators who make "how to organize your CC" videos and offer an early build. One video from them reaches more players than any post. |
| Discord servers (CC creators' and Sims communities) | Only where self-promotion channels exist. |
| CurseForge | It hosts Sims 4 mods and has its own mod manager **(check whether third-party tools may be listed)**; possibly a competitor. Low priority. |

Timing: post after the release is signed, or at least has a few weeks of beta-tester feedback. A first impression of "Windows says it's dangerous" is hard to undo.

### 7.3 Beta testers first

Before the public launch, run a small closed beta of 5–15 players: friends, plus a call on Tumblr or Discord. Choose testers with big, messy Mods folders. Use the pre-release channel, and give them a short form: what confused you, what went wrong, how big is your Mods folder. Beta testers' real libraries will find the misdetections and edge cases a sandbox can't.

### 7.4 Inside the app

- **First-run cards:** the three safety cards from PLAN_PACKAGING section 6. Design page first.
- **A Help menu** (a `?` button in the top bar):
  - User guide: opens the site or the README in the browser.
  - What's new
  - Check for updates
  - Report a problem (section 8)
  - Open logs folder
  - About: version, licence, third-party notices, disclaimer, the network note. Design page first.
- **Contextual help:** short "?" tooltips on the wizard's harder words (template tokens, Resource.cfg depth, "too deep"), linking to the guide's section.
- **The version** shown small in the sidebar footer, so a user can say which version they have.

## 8. Support

### 8.1 Channels

Most players don't have a GitHub account, so offer two ways in:
1. **GitHub Issues**, with issue forms (`.github/ISSUE_TEMPLATE/bug.yml`, `idea.yml`). The forms ask for the app version, Windows version, the size of the Mods folder, what happened, and an attached diagnostics file.
2. **A no-account option.** Owner's choice:
   - **a Discord server:** a community, and beta testers can talk; the cost is moderation time
   - **a simple form** (for example Google Forms) that accepts a file upload: low effort, one-way
   - **an email address:** simplest; keep a separate address from the personal one

The app's Report a problem, the site and the README all link to the same place.

### 8.2 Report a problem (in the app)

1. Builds `CC Organizer diagnostics <date>.zip` on the Desktop, after the user agrees. It contains:
   - the app version, Windows version, .NET version
   - the game version (from `GameVersion.txt`, if present)
   - the last 3 log files
   - counts from the index: files, kinds, problems, last batches and their states
   - **never** file contents, the DB itself, or thumbnails
2. **Paths are anonymised before zipping:** the user profile becomes `%USERPROFILE%`. Mod file names do stay in logs; say so in the dialog, so users can choose.
3. Opens the support page (8.1) in the browser. Nothing is uploaded by the app itself: the user attaches the zip. That keeps the "only one network call" promise true.

### 8.3 Crashes

- Unhandled exceptions are already logged.
- Add a friendly dialog: "Something went wrong. Your files are safe: changes in progress can be resumed or rolled back from History." Buttons: **Copy details**, **Report a problem**, **Close**.
- After a crash, the journal's recovery banner already handles a batch that was cut short.

### 8.4 Triage and fixing

- Labels: `bug`, `misdetected` (wrong category or creator), `idea`, `question`, `needs-info`, `safety` (anything near file loss, handled first).
- A `misdetected` report needs one example file name and what it should be. Ask for the file itself only privately, and never commit it (CLAUDE.md rule 6: `tests/fixtures/private/`).
- **Hotfix path:** a safety or crash bug gets a patch release (`0.3.1`) through the same pipeline, the same week. Normal fixes ride the next release.
- Each release's notes have a **Known issues** section, so repeat reports can be answered with a link.
- Repeated questions go into the FAQ (README or site), and the answer can be a link.

### 8.5 After a game patch

EA patches often break **script mods**; CC Organizer can't fix those. Add an FAQ entry: "After a game update, check the script mod creators' pages for updates. CC Organizer shows which of your files are script mods, under Script Mods in the sidebar."

If the game changes how `Resource.cfg` or the Mods folder works, that's a hotfix for us.

## 9. Work order

Each step is small and keeps the build green (CLAUDE.md rules 25 and 26). Steps 1–3 come before any public link.

1. **Installer in the repo:**
   - `installer/CCOrganizer.iss`: per-user default, stable file name, `AppMutex`, the update `[Run]` entry
   - the app's mutex
   - a real icon (PLAN_PACKAGING 1.3)
   - the installer ships `LICENSE`, `THIRD-PARTY-NOTICES.txt` and the `licenses\` folder next to the app

   **Done when:** a local compile installs per user with no admin prompt, and a second install over it keeps the data folder.
2. **CI:** build, test and format on push; a draft release with the setup, the checksum and `update.json` on a tag.

   **Done when:** a `v0.2.0-beta.2` tag produces a draft release that installs on Windows Sandbox.
3. **Help menu, About and Report a problem:** design page first, then the UI, then headless tests.

   **Done when:** the diagnostics zip has no user profile path and no file contents (test).
4. **`IUpdateService` and the update pill:** check, download, verify, install on click or on close, and What's new. Tests use a fake feed and a local HTTP handler, never the network.

   When it ships, update the privacy section of `CODE_SIGNING_POLICY.md`: the update check is then the one network call (to GitHub, and it can be turned off).

   **Done when:** the version from step 2 updates itself to the next tag on Windows Sandbox, with no prompts, and reopens.
5. **Copy `index.db` before migrations**, and the FAQ entry on going back to an older version.
6. **LICENSE, then signing** (the licence decides whether SignPath is possible). Sign in CI.
7. **Closed beta** (7.3) on the pre-release channel; fix what they find.
8. **Landing page**, video, screenshots; then the community posts (7.2).
9. **Later:** the rules feed (section 4), a beta-channel switch in Settings, and the site's guide page.

Update `docs/TECHNICAL.md` with each step that changes behaviour (rule 28). Ask before adding any NuGet package: none is planned, since `HttpClient`, `System.Text.Json`, `System.Security.Cryptography` and `System.IO.Compression` are all in .NET.

## 10. Open questions for the owner

1. **Install for:** "me only" by default (silent updates, no admin), with "all users" as an option. OK?
2. **Updates:** check automatically by default and ask before installing (recommended), or only check when asked?
3. **Support:** GitHub Issues plus which no-account option: Discord, a form, or email?
4. **Licence:** MIT, GPL or all rights reserved? This also decides free SignPath signing.
5. **Signing:** stay unsigned for the closed beta and sign before the public launch, budget permitting?
6. **Public name and icon:** "CC Organizer" final? Who makes the icon?
7. **Beta testers:** do you have 5–15 players in mind, or should the plan include a public call for testers?
8. **Landing page:** GitHub Pages at `nottea15.github.io/SimsCCOrganizer`, or a custom domain later?
9. **Languages:** the installer offers Ukrainian, but the app is English only. Keep it that way for now, or plan app translations?
