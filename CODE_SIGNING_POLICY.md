# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## What is signed

Only official releases of CC Organizer are signed:
- `CCOrganizer.exe` and the app's own libraries (`SimsModManager.Core.dll`)
- the installer, `CCOrganizer-Setup.exe`

Third-party libraries shipped with the app are not re-signed by this project; their own authors publish them (see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)).

Every signed file is built by GitHub Actions on GitHub-hosted runners, directly from the source code in this public repository. Nothing built on a personal computer is signed. Each signing request is approved by hand before it is signed.

Download CC Organizer only from this repository's [Releases page](https://github.com/nottea15/SimsCCOrganizer/releases). To check a download, right-click the file → **Properties** → **Digital Signatures**: the signer should be *SignPath Foundation*.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [nottea15](https://github.com/nottea15) |
| Approvers | [nottea15](https://github.com/nottea15) |

Committers and reviewers can change the source code; every change is reviewed before it is merged. Approvers decide which builds are signed and released. All team members use multi-factor authentication on GitHub and SignPath.

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

CC Organizer works on your own computer only. It reads and organizes the files in your Sims 4 folder and keeps its own data (library index, backups, trash, preview pictures and logs) in `%LocalAppData%\SimsModManager`. It has no telemetry, no accounts and no ads.

## Reporting a problem

If you think a signed file was not built from this repository, or you find a security problem, please open an issue on [GitHub](https://github.com/nottea15/SimsCCOrganizer/issues).
