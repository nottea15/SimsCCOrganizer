# Plan: Packaging, Deployment and a Presentable Release

Status: proposal for the owner. This expands DEVELOPMENT_PLAN Phase 10 ("Ship it"). Nothing here is built yet.
Items marked **(unverified)** are from memory and need a quick check against current docs before relying on them
(no web access was used for the first draft; section 2.3 was checked against docs.velopack.io on 2026-12-11).

## 0. Where we start

- App: `src/SimsModManager.App`, `AssemblyName` = `CCOrganizer` (WinExe), `net10.0`, Avalonia 12.2.1.
- Uncommitted Velopack work: `Velopack 1.2.161` in `Directory.Packages.props`, `VelopackApp.Build().Run()` as the
  first line of `Program.Main`, `PackageReference` in the App csproj. This is the right place for the hook: it must run
  before Avalonia starts, because the installer launches `CCOrganizer.exe --veloapp-install` etc. and expects a fast exit.
- `Directory.Build.props` already has `Version` 0.1.0, `Product` "CC Organizer", but `Company` is `SimsModManager` (a placeholder).
- Icon: done (2026-12-14). `Assets/ccorganizer.ico`, built from `design/icon/app-icon.svg` (the app's top-bar brand mark) by `design/icon/build-icons.mjs`; used by the exe, the window, the installer and the site.
- No LICENSE, README, `.github/`. `docs/` and `design/` exist.
- User data already lives outside the install folder: `%LocalAppData%\SimsModManager\{logs,backups,trash,thumbs,index.db}`
  (`ProductInfo.AppDataFolderName`). That is exactly what we want: Velopack installs to `%LocalAppData%\CCOrganizer\`, so updates
  and uninstalls never touch the user's index, backups or trash.
  - Note `ThumbnailStore` hard-codes `"SimsModManager"` instead of `ProductInfo.AppDataFolderName`; fix before release (tiny cleanup, same value).
- Verdict on Velopack: **keep it.** Per-user install (no admin/UAC), one `Setup.exe`, delta updates, works with GitHub Releases,
  actively maintained, MIT. Alternatives (MSIX needs signing and a Store/sideload story; Inno Setup has no updater; Squirrel.Windows is the
  unmaintained ancestor) are worse for a hobby project. No strong reason against it.

## 1. Build output

### 1.1 Publish settings
.NET terms, briefly:
- *Framework-dependent* = small, but the user must have the .NET 10 Desktop runtime. A non-technical Sims player will not.
- *Self-contained* = the runtime is copied next to the exe. Bigger, but nothing to install. **Recommended.**
- *Single-file* = bundles everything into one exe (extracts natives at run time). Not needed: Velopack already ships one installer,
  and a folder of files updates better with deltas. **Deviation from DEVELOPMENT_PLAN Phase 10 step 1**: skip `PublishSingleFile`.
- *ReadyToRun (R2R)* = precompiled native code alongside IL, so startup is faster (less JIT). Adds ~20-30% size. **Recommended on.**
- *Trimming* = removes "unused" code. Risky with Avalonia (XAML loading, bindings and DI use reflection; compiled bindings help but
  the trimmer still breaks things such as `Avalonia.Fonts.Inter`, SQLite native loading, LlamaLogic). **Do not trim** in v1.
  *Native AOT*: same story, later at best.

Add a publish profile `src/SimsModManager.App/Properties/PublishProfiles/win-x64.pubxml` (a plain MSBuild file; CI calls it with
`-p:PublishProfile=win-x64`):
```xml
<Project>
  <PropertyGroup>
    <Configuration>Release</Configuration>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <SelfContained>true</SelfContained>
    <PublishSingleFile>false</PublishSingleFile>
    <PublishReadyToRun>true</PublishReadyToRun>
    <PublishTrimmed>false</PublishTrimmed>
    <DebugType>embedded</DebugType>
    <PublishDir>$(MSBuildThisFileDirectory)..\..\..\..\artifacts\publish\</PublishDir>
  </PropertyGroup>
</Project>
```
Publish to `artifacts/` (add to `.gitignore`), never into the normal `bin` folders.

- Size estimate **(unverified)**: publish folder ~90-130 MB (runtime ~70 MB, Avalonia + Skia ~25 MB, R2R overhead); `Setup.exe` ~45-60 MB
  (Velopack compresses with zstd); a delta update is typically a few MB. Check that the folder holds only `win-x64` natives.
- x64 only. Arm64 Windows runs x64 under emulation; add `win-arm64` later only if asked.
- Windows 10 1809+ / Windows 11 is fine (the manifest already targets Windows 10).

### 1.2 Version numbers
- SemVer `MAJOR.MINOR.PATCH`, pre-releases like `0.2.0-beta.1` (Velopack supports SemVer2; pre-release = separate channel, see 2.5).
- Single source of truth: `<Version>` in `Directory.Build.props` (already there). The git tag `vX.Y.Z` must equal it; CI fails if not.
  CI passes the tag to `vpk pack -v` and to `dotnet publish -p:Version=...` so the exe, the package and the tag cannot drift.
- Start at `0.x` ("early access"); `1.0.0` once Phase 9/10 done and a real Sims folder survived a full organize + undo (owner's machine, by her).
- Show it at run time via `typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()` (strip the `+commit` suffix).

### 1.3 Metadata
In the App csproj (not in Directory.Build.props, tests do not need it):
```xml
<ApplicationIcon>Assets\ccorganizer.ico</ApplicationIcon>
<Company>TBD (owner's name / handle)</Company>
<Authors>$(Company)</Authors>
<Product>CC Organizer</Product>
<Description>Organize, deduplicate and safely clean up your Sims 4 custom content.</Description>
<Copyright>Copyright (c) 2026 $(Company)</Copyright>
<AssemblyTitle>CC Organizer</AssemblyTitle>
```
These become the exe's Properties > Details tab (file description, product, copyright) and appear in Task Manager and in SmartScreen's dialog.
- Icon: one multi-size `.ico` (16, 24, 32, 48, 64, 128, 256 px, PNG-compressed 256) designed to look right on the dark UI. Use for the exe
  (`ApplicationIcon`), the window (`Icon=` in `MainWindow.axaml`), and Velopack (`--icon`). Replace `avalonia-logo.ico`; keep a source SVG in `design/`.
- Also change `Company` from `SimsModManager` and `AssemblyName`/`packId` stay `CCOrganizer` (never change packId after the first release; it is the install identity).

## 2. Installer and updates (Velopack)

### 2.1 Tooling
`vpk` is a separate .NET global tool (the packer); the `Velopack` NuGet package is the in-app library. Keep their versions equal
(**unverified** but documented recommendation):
```powershell
dotnet tool install -g vpk --version 1.2.161
```
(Prefer a tool manifest `dotnet new tool-manifest; dotnet tool install vpk --version 1.2.161` so CI and the owner use the same version.)
Never run `vpk` against a Mods folder; it only reads `artifacts/publish`.

### 2.2 Pack command line
```powershell
dotnet publish src/SimsModManager.App -p:PublishProfile=win-x64 -p:Version=0.1.0
vpk pack `
  --packId CCOrganizer --packVersion 0.1.0 `
  --packDir artifacts/publish --mainExe CCOrganizer.exe `
  --packTitle "CC Organizer" --packAuthors "<Company>" `
  --icon src/SimsModManager.App/Assets/ccorganizer.ico `
  --releaseNotes docs/release-notes/0.1.0.md `
  --msi --instLocation Either `
  --outputDir artifacts/releases
```
Flag names are from memory of vpk 0.0.x/1.x **(unverified; confirm with `vpk pack -h`)**; short forms `-u -v -p -e` exist too.
Outputs in `artifacts/releases`: `CCOrganizer-win-Setup.exe` (the quick install), the `.msi` wizard installer (the main download, from `--msi`), `CCOrganizer-0.1.0-full.nupkg`,
`CCOrganizer-0.1.0-delta.nupkg` (from the 2nd release on), `releases.win.json`, `RELEASES`, optionally `CCOrganizer-win-Portable.zip`.
Optional `--splashImage` for a branded installer splash.

### 2.3 Two downloads: an installer wizard (MSI) and a one-click Setup.exe
The owner wants a friendlier installer where the user can choose where the app goes. Velopack's `Setup.exe` can't do that: it is a
one-click installer with no wizard, always installing to `%LocalAppData%\{packId}`; a folder can only be given on the command line
(`Setup.exe --installto <dir>`), and not a protected one like Program Files. Velopack can also build an **MSI** (`vpk pack --msi`), which
has a wizard and keeps Velopack's updates. Checked against docs.velopack.io (2026-12-11):
- `--instLocation PerUser | PerMachine | Either` (default Either) sets where the MSI installs: PerUser to `%LocalAppData%\{packId}`,
  PerMachine to `Program Files\{publisher}\{packTitle}`.
- The `VELOPACK_INSTALLDIR` property sets the folder "in both the UI and silent installs"
  (`msiexec /i CCOrganizer.msi VELOPACK_INSTALLDIR="D:\Apps\CC Organizer"`).
- **Not confirmed:** whether the MSI wizard has a *Browse…* page for picking any folder, or only the per-user / all-users choice.

**Plan:**
1. **Spike first** (half a day, in a Windows Sandbox or VM): `vpk pack --msi --instLocation Either`. Install it with the wizard and write
   down every page. Check that: a folder can be picked (if the wizard offers it); a PerMachine install updates (expect a UAC prompt per
   update); uninstall leaves `%LocalAppData%\SimsModManager`; the Start menu shortcut works.
2. **If the wizard lets the user pick a folder, or the per-user / all-users choice is enough:** ship two downloads on every release:
   - `CCOrganizer-Setup.msi`: the main "Download" button. Wizard pages: welcome, license/disclaimer, install for me / for everyone,
     folder (if offered), install. Default: just for me (no admin, silent updates).
   - `CCOrganizer-win-Setup.exe`: "Quick install", one click, no questions.
   Both update through Velopack, from the same release feed.
3. **If the MSI wizard is too limited for the owner:** fall back to **Inno Setup** (free, classic Next → Destination → Install wizard with
   *Browse…*, Start menu and desktop shortcut checkboxes, run-after-install). The cost: no Velopack deltas. The app's update service
   would then only check GitHub Releases and say "Version X is out" with a download link (the user runs the new installer). Don't wrap
   Velopack inside Inno Setup: its updater expects the folder layout its own installer makes.

**Trade-off to tell users (README, wizard text):** an install for everyone (Program Files) asks for administrator permission on every
update; an install just for you updates silently. Either way the app's data (index, backups, trash, logs in
`%LocalAppData%\SimsModManager`) is per user and never in the install folder, so the folder choice can't affect the safety net.

Rules for the update service (2.6) when the app is in Program Files: never apply an update without the user's click (it raises UAC);
`UpdateManager` must report "needs administrator" cleanly instead of failing half-way **(check in the spike)**.

### 2.4 What the user experiences
- **Install (MSI, main download):** the wizard described in 2.3; the app starts at the end (checkbox). Start menu shortcut "CC Organizer",
  desktop shortcut optional, an "Apps & features" uninstall entry.
- **Install (quick Setup.exe):** double-click -> small progress splash, no admin prompt, no wizard pages -> app starts. Installs to
  `%LocalAppData%\CCOrganizer\current\`, creates a Start menu shortcut and, by default, a Desktop shortcut **(unverified; can be adjusted via `--shortcuts`)**,
  and an "Apps & features" uninstall entry.
- **Update:** app checks in the background (see 2.6), downloads the delta, and shows "Version X is ready. Restart to update." Velopack swaps the
  `current` folder on restart, so a running app is never overwritten. Settings, DB, backups and trash in `%LocalAppData%\SimsModManager` are untouched.
- **Uninstall:** Windows Settings > Apps > CC Organizer (or Start menu) removes the install folder and shortcuts. It does **not** remove
  `%LocalAppData%\SimsModManager` (journal, trash, backups are the user's safety net). Document this in the README and offer an
  "Open data folder" button in the About/Settings screen. Never delete user data automatically from a Velopack uninstall hook.
- Also: a portable zip is built for people who refuse installers; portable builds do not auto-update.

### 2.5 Channels and deltas
- Deltas are automatic: before each `vpk pack`, fetch the previous release so vpk can diff against it:
  `vpk download github --repoUrl https://github.com/<owner>/<repo>` (CI step; **unverified** flags). Keep at least the last full + a few deltas.
- Channels: default channel `win` for stable. Pre-releases: `vpk pack --channel beta` and in-app opt-in "Receive beta updates" (later; not for v0.1).
- Never ship an update that changes the DB schema without a migration (rule 29); first run after update must be able to open the old `index.db`.

### 2.6 In-app update check (small, follows MVVM and DI)
- `IUpdateService` (App) wrapping `UpdateManager(new GithubSource(repoUrl, null, prerelease: false))`; registered in DI like other services; ViewModel
  shows state: Idle / Checking / Downloading n% / Ready / Error. Check at startup (delayed ~10 s, non-blocking, errors only logged) and via "Check for updates" button.
- `UpdateManager.IsInstalled` is false when run from `dotnet run`/the IDE: the service must no-op there (and in headless tests).
- **Safety rules apply:** do not apply/restart while an Organize/Merge/Undo batch is running or `GameProcessWatcher` says the game is running; never auto-restart,
  only on user click or on next normal launch (`ApplyUpdatesAndExit` on user action, `WaitExitThenApplyUpdate` at exit).
- Opt-out: a "Check for updates automatically" setting, default on. The only network call the app makes is to GitHub for the update feed; say so in the README privacy note.
- Core stays free of Velopack (rule 8 is about UI, but keep it in App anyway); add tests for the ViewModel state machine with a fake `IUpdateService`.

### 2.7 Hosting
GitHub Releases on a public repo: free, supported directly by `GithubSource`, `vpk upload github`, no server. Requirements: repo public (or a token for private,
which is bad for end users). Mark each release non-pre-release for the stable channel. Alternative later: any static host (S3/Cloudflare R2) with `SimpleWebSource`.

## 3. Code signing

Without signing, Windows SmartScreen shows "Windows protected your PC / unknown publisher" on `Setup.exe`; the user must click *More info > Run anyway*.
Reputation builds per file hash/publisher over downloads, so each unsigned release may re-trigger it. Browsers may also warn on download. Antivirus false
positives on unsigned self-contained exes are common (submit false-positive reports to Microsoft Defender if hit).

| Option | Rough cost | Effect |
|---|---|---|
| None (v0.x beta) | 0 | SmartScreen warning; fine for a few friends if the README explains it and shows the SHA-256 |
| Azure Trusted Signing (now "Artifact Signing") | ~$10/month **(unverified)**; needs identity validation; individual-developer eligibility depends on country/region **(unverified)** | Publisher name shown; reputation faster than OV; vpk supports it via `--azureTrustedSignFile` **(unverified flag)** |
| OV code-signing certificate | ~$100-400/year; since 2023 keys must live on hardware/cloud HSM | Signed; SmartScreen reputation still builds slowly |
| EV certificate | ~$250-500/year | Historically instant SmartScreen trust; that advantage was reduced in 2024 **(unverified)** |
| SignPath Foundation (free for OSS) | free, application required, needs open-source license | Good fit if the repo is OSS **(unverified)** |

**Recommendation:** ship v0.x unsigned with honest README text; apply for Trusted Signing (or SignPath if OSS) before 1.0. Sign both `CCOrganizer.exe` and `Setup.exe`
(vpk signs the contents when given signing params), and the update packages are verified by Velopack's own hashes regardless.
Publish SHA-256 checksums in the release body.

## 4. CI (GitHub Actions sketch; do not create the file yet)

`.github/workflows/release.yml`: build and test on every push/PR; pack and release only on tags `v*`.
```yaml
name: ci-release
on:
  push:
    branches: [main]
    tags: ['v*']
  pull_request:

jobs:
  build-test:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with: { global-json-file: global.json }   # or dotnet-version: 10.0.x
      - run: dotnet build -c Release --nologo           # warnings are errors, so this is also the lint gate
      - run: dotnet test -c Release --no-build --nologo

  release:
    needs: build-test
    if: startsWith(github.ref, 'refs/tags/v')
    runs-on: windows-latest
    permissions: { contents: write }
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with: { dotnet-version: 10.0.x }
      - name: Version from tag
        shell: pwsh
        run: |
          $v = '${{ github.ref_name }}'.TrimStart('v')
          "VERSION=$v" >> $env:GITHUB_ENV
      - name: Tag must match Directory.Build.props
        shell: pwsh
        run: |
          $p = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version | Where-Object { $_ }
          if ($p -ne $env:VERSION) { throw "Tag $env:VERSION != props $p" }
      - run: dotnet tool install -g vpk --version 1.2.161
      - run: dotnet publish src/SimsModManager.App -p:PublishProfile=win-x64 -p:Version=$env:VERSION
      - name: Fetch previous release (for deltas)
        run: vpk download github --repoUrl ${{ github.server_url }}/${{ github.repository }} --token ${{ secrets.GITHUB_TOKEN }} -o artifacts/releases
        continue-on-error: true            # first release has nothing to download
      - name: Pack
        run: >
          vpk pack --packId CCOrganizer --packVersion $env:VERSION --packDir artifacts/publish
          --mainExe CCOrganizer.exe --packTitle "CC Organizer" --icon src/SimsModManager.App/Assets/ccorganizer.ico
          --releaseNotes docs/release-notes/$env:VERSION.md -o artifacts/releases
          --msi --instLocation Either
      # - name: Sign (later): add the Trusted Signing step/params here, before upload
      - name: Upload to GitHub Release
        run: >
          vpk upload github --repoUrl ${{ github.server_url }}/${{ github.repository }}
          --token ${{ secrets.GITHUB_TOKEN }} --tag v$env:VERSION --releaseName "CC Organizer $env:VERSION"
          --publish -o artifacts/releases
```
Notes: tests include Avalonia.Headless and use no display, so `windows-latest` works. Tests never touch a real Sims folder (rule 1). Use `--publish` only
once happy; start with drafts (omit `--publish`) so the owner reviews the release page first. Pin action versions by SHA later. `GITHUB_TOKEN` is enough; no PAT.

## 5. A presentable release

### 5.1 README (root `README.md`)
Order: logo + one-line pitch -> hero screenshot -> "Why" (3 bullets: reads file contents not names, nothing is ever deleted, every change undoable) ->
Download button (latest release `Setup.exe`) + SmartScreen note -> feature gallery (4-6 screenshots) -> Safety model -> Requirements (Windows 10/11 x64, no .NET needed) ->
Where data lives / uninstall -> Build from source (`dotnet build`, `dotnet test`) -> Disclaimer -> License.
- **Screenshots come from the existing headless mechanism:** `SMM_SNAPSHOT_DIR=D:\tmp\shots dotnet test tests/SimsModManager.App.Tests` writes numbered PNGs
  (`22b-categories-valid.png`, `23-categories-renamed-library.png`...). Pick the best 5-6 (library, organize preview, duplicates, history/undo, categories), copy to
  `docs/images/` at a consistent size. Caveat: they use synthetic/fake data, which is good (no one's CC names or Sims 4 art) but check that no thumbnails show EA assets.
  Optional later: a dedicated test that produces named "marketing" shots with nicer data.
- Do not point `SMM_SNAPSHOT_DIR` into the repo `bin`; use a temp folder.
- **GIF/video:** 15-30 s loop: pick folder -> scan -> organize preview -> apply -> undo. Record against the SandboxGen fake folder (`tools/SimsModManager.SandboxGen`),
  never a real Mods folder. ScreenToGif (free) or ShareX -> GIF under ~5 MB for the README (or an MP4 attached to the release / uploaded to the repo as a user-attachment).
  Keep the window at 1280x800, dark theme, Windows scaling 100%.

### 5.2 Release notes and changelog
- `CHANGELOG.md` in "Keep a Changelog" style (Added / Changed / Fixed / Safety), newest first, one section per version with date. Plain language for players, not commit logs.
- One short file per release `docs/release-notes/<version>.md` (feeds `vpk --releaseNotes`, shown in the update prompt, and pasted as the GitHub release body).
  Template: 1-sentence summary, "What's new" (3-5 bullets), "Fixes", "Known issues", "Upgrade notes" (data-folder or schema changes), checksums.
- Optionally GitHub's auto-generated notes as a draft base, then rewrite by hand.

### 5.3 Landing page (optional)
GitHub Pages from `/docs` or a `gh-pages` branch: single static page reusing the README hero, screenshots, GIF, download button and FAQ ("Is it safe? Does it delete
anything? Will it break my game?"). Reuse tokens from `design/ui-mockup.html`. Low priority: do after the first public release; the README does 90% of the job.
Note `docs/` already holds internal planning files, so prefer a separate `site/` folder with a Pages workflow.

### 5.4 In the app
- **About box** (design an HTML mock in `design/` first, per the owner's rule): icon, name, version (+ commit short hash), "Check for updates", "Open logs folder",
  "Open data folder", link to GitHub/issues, license, third-party notices, disclaimer text. Reached from a menu/footer item in the shell. Version also in the
  window title or sidebar footer (small, muted).
- **Third-party notices:** Avalonia (MIT), LlamaLogic.Packages, Velopack (MIT), Serilog (Apache-2.0), CommunityToolkit.Mvvm (MIT), SQLite etc. Generate a
  `THIRD-PARTY-NOTICES.md` (manually or via `dotnet-project-licenses`, ask before adding any tool) and ship it with the app.
- **Crash/diagnostics:** the existing Serilog file log is the support channel; the "Copy diagnostics" button (version, OS, .NET, last log lines, no file contents) makes bug reports easy.

### 5.5 License
Owner decision. MIT is the simplest and fits all dependencies; Apache-2.0 adds a patent grant; GPL-3.0 keeps forks open; "source-available / all rights reserved" is possible if she does
not want forks. If SignPath-free signing is wanted, an OSI license is required. Either way add a `LICENSE` file before the repo goes public, and keep `tests/fixtures/private/` out of git (rule 6).

### 5.6 Disclaimer (README, About box, landing page, installer description)
> CC Organizer is an unofficial, fan-made tool. It is not affiliated with, endorsed by or sponsored by Electronic Arts Inc. or Maxis. "The Sims" is a trademark of
> Electronic Arts Inc. All other trademarks belong to their owners. This tool does not include or distribute any game content or other creators' custom content.
Rules of thumb: name the game only in text ("for The Sims 4"), no EA/Maxis/Sims logos, plumbob, or game screenshots/art in the icon, README or site; the app icon must be original
(avoid a plumbob lookalike). Reference EA's User-Generated Content / fan-site policy **(unverified; read the current text before 1.0)**.

## 6. First-run safety messaging
There is already a `FirstRunView` ("The first scan only reads your files"). Extend it, with design page first, to a short 3-card intro shown once (flag in settings, re-openable from About):
1. **Reads, never guesses blindly:** "Scanning only reads your files. Nothing changes until you press Apply."
2. **Nothing is deleted:** "Removed files go to CC Organizer's trash (or the Recycle Bin). Only 'Purge' deletes for good, and it asks first."
3. **Undo and backup:** "Every change is recorded and can be undone from History. Before a big reorganize we offer a full backup zip of your Mods folder (needs free disk space about the size of your Mods)."
Plus: "Close The Sims 4 before organizing; the app refuses to change files while the game is running", and "Tip: also keep your own backup of `Documents\Electronic Arts\The Sims 4`".
In the installer/README: where the backups/trash/logs live (`%LocalAppData%\SimsModManager\...`) and that uninstalling keeps them (see 2.3 and 2.4). After the first organize, offer to delete `localthumbcache.package` (domain cheat-sheet).

## 7. Work order (fits CLAUDE.md rule 25/26: small steps, build stays green)
1. Commit the Velopack plumbing; add `IUpdateService` + tests (no-op when not installed). Fix the `ThumbnailStore` folder constant.
2. Real icon + metadata + publish profile; local `dotnet publish` to `artifacts/`; run the published exe from there (not from `bin`).
2a. **Installer spike (2.3):** build the MSI, walk through its wizard, and decide MSI + Setup.exe or Inno Setup with the owner.
3. Local `vpk pack`, install on a clean Windows VM/Sandbox, then pack 0.1.1 and verify the delta update, uninstall and that data folder survives. Do it for both a per-user and an all-users MSI install.
4. About box + first-run cards (design page, then UI, then headless tests + snapshots).
5. README, screenshots, GIF, LICENSE, disclaimer, changelog.
6. CI workflow on a private test repo or draft releases; then the public repo.
7. Signing (before 1.0), landing page (optional).

## 8. Release checklist (per version)
- [ ] All phases for this release done; `dotnet build` 0 warnings, `dotnet test` green; code-reviewer run on file-operation changes.
- [ ] DB migrations numbered, old `index.db` opens (test with the previous release's database).
- [ ] Bump `<Version>` in `Directory.Build.props`; add `docs/release-notes/X.Y.Z.md` and a `CHANGELOG.md` entry; update `docs/TECHNICAL.md` if behavior changed.
- [ ] Regenerate screenshots (`SMM_SNAPSHOT_DIR`), refresh README images if the UI changed.
- [ ] Merge to `main`, tag `vX.Y.Z`, push the tag (owner action).
- [ ] CI green; draft release created with Setup.exe, the MSI, nupkgs, `releases.win.json`, portable zip, checksums.
- [ ] Install the draft on a clean machine/VM; previous version updates to it; test the MSI wizard (per-user and all-users) and the quick Setup.exe; app starts, scan of the sandbox works, uninstall leaves data.
- [ ] SmartScreen/AV check (unsigned: note it in release body). Publish the release.
- [ ] Verify in-app "Check for updates" from the previous version sees it.
- [ ] Announce (wherever the owner's community is); watch issues for 48 h.

## 9. Open questions for the owner
1. Public GitHub repo (needed for free Releases + SignPath) or private/other hosting? Repo owner/name for `repoUrl`?
2. License: MIT, Apache-2.0, GPL-3.0 or all rights reserved?
3. Company/author name for metadata and copyright: personal name, handle, or a project name? (`Company` is currently `SimsModManager`.)
4. App identity: is "CC Organizer" the final public name (check it is not taken/confusing) and who designs the icon/logo?
5. Signing: ship unsigned for 0.x, or budget ~$10/month for Trusted Signing (check eligibility) before the first public release?
6. Desktop shortcut on install: yes or no? Auto-update default on, or ask on first run?
7. Beta channel for early testers, or stable only?
8. Landing page wanted at launch, or README only?
9. OK to deviate from Phase 10 (no single-file; self-contained + R2R + Velopack folder package)?
10. Telemetry: none (recommended; only the update-feed request). Confirm.
11. Support channel (GitHub Issues, Discord, Tumblr?) to link from About and README.
12. Installer: OK with the MSI wizard as the main download and the one-click Setup.exe as "Quick install" (2.3)? If the MSI wizard can't pick a folder, is "just for me / for everyone" enough, or switch to Inno Setup and give up automatic updates?
