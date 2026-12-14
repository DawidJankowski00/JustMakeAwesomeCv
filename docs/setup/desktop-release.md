# Desktop app releases

Windows releases of the local edition are built with [Velopack](https://velopack.io) and published in this repository's [GitHub Releases](https://github.com/DawidJankowski00/JustMakeAwesomeCv/releases). The installed apps read their updates from there, without a token. There is no macOS package of the local edition yet. For how the app looks to its users, see the [user guide](../desktop/user-guide.md).

## Where the apps read updates

`updateUrl` in `src/desktop/Jmac.Desktop/appsettings.json` (embedded in the app) is this repository, so every build has it; a build not installed by the installer never checks. The update feed must be **public** because the app has no token. `-UpdateUrl` of the release script replaces the address for one build only (a local folder, to try an update). The app also accepts an https folder (any static host with public read access) with the files `vpk pack` writes.

Versions 0.4.0 and earlier were built without an update address: they have to install the first version with one by hand, with its installer. Every later version updates itself. Versions 0.4.1 to 0.4.3 read an earlier releases-only repository; version 0.4.4 was also published there and moves them to this one.

## Releasing a version

GitHub Actions are turned off in this repository, so a release is built and published from a Windows computer with the [GitHub CLI](https://cli.github.com) signed in as the owner (`gh auth login`):

```powershell
powershell -File .github/scripts/desktop-release.ps1 -Version 0.4.1
powershell -File .github/scripts/desktop-publish.ps1 -Version 0.4.1 -NotesFile artifacts\releases\release-notes-0.4.1.md
```

1. `desktop-release.ps1` downloads the latest release of this repository into `artifacts/releases/` (so that `vpk pack` also makes a **delta** package, a small update instead of the whole app; `-NoDelta` skips it), builds the desktop app (self-contained, .NET and the Windows App SDK included), the local API with the web app, the MCP server and the browser extension, and packs them: `JustMakeAwsomeCv-win-Setup.exe`, `JustMakeAwsomeCv-win-Portable.zip`, the full and delta packages and the `releases.win.json` feed.
2. `desktop-publish.ps1` checks that the packaged app reads its updates from this repository, that every file of that version is there and that the version is not released yet, then creates the release **JustMakeAwsomeCv 0.4.1** (tag `v0.4.1`) here with those files. A version with a suffix (`0.5.0-beta.1`) is published as a pre-release, and the apps do not take it as an update.

Write the release notes (what is new and fixed, for users) in a file first. Keep `artifacts/releases/` between releases, or let the next build download the previous release.

The version is `major.minor.patch` (and optionally a `-suffix`). Windows shows the numbers only.

The **Desktop release** workflow (`.github/workflows/desktop-release.yml`) does the same from a `desktop-v*` tag when Actions are on (repository variable `DESKTOP_RELEASES_REPO` and secret `DESKTOP_RELEASES_TOKEN`: a fine-grained token with **Contents: read and write** on the repository the apps update from). It is not used while Actions are off.

## Code signing

The package is not signed: SmartScreen warns the first time ("More info → Run anyway"). To remove the warning, use Azure Trusted Signing (about 10 USD a month): pass `--azureTrustedSignFile` to `vpk pack`.

## Building a Windows release locally

To build the Windows installer locally without GitHub Actions, run `.github/scripts/desktop-release.ps1` from PowerShell:

```powershell
powershell -File .github/scripts/desktop-release.ps1 -Version 0.2.0
```

The script publishes all three components with the same `-p:Version` (so the desktop app and the local API report matching versions) into `artifacts/publish/` and packs them with Velopack into `artifacts/releases/` (`artifacts/` is git-ignored, so the build output stays outside git):

- the desktop app (`Jmac.Desktop.exe`, self-contained with .NET and the Windows App SDK),
- the local API and web app (`api/Jmac.Api.exe` + `api/wwwroot/`),
- the MCP server (`mcp/Jmac.Mcp.exe`, which the desktop app copies into the user's data folder on start).

If `artifacts/releases/` already contains the previous version (or the script downloaded it from this repository), `vpk pack` also produces a small delta package (`JustMakeAwsomeCv-<version>-delta.nupkg`).

## Data folder, updates and uninstall

Velopack installs the application under `%LocalAppData%\JustMakeAwsomeCv` and replaces only that folder during updates. User data — the desktop SQLite database, the local API database (`server/jmac.db`), uploaded files (`server/files/`), keys, backups, logs and the installed MCP server — lives separately in `%UserProfile%\JustMakeAwsomeCv`.

- **Updates:** clicking **Restart now** (or restarting the app when an update is pending) stops the local API gracefully before Velopack swaps the version folder, then starts the new version. User data is never touched.
- **Uninstall:** running **Uninstall** from Windows Settings (or `%LocalAppData%\JustMakeAwsomeCv\Update.exe uninstall`) stops the local API and removes only the installation folder (`%LocalAppData%\JustMakeAwsomeCv`). **The data folder (`%UserProfile%\JustMakeAwsomeCv`) is kept**, so reinstalling or upgrading later preserves all offers, CVs, files and settings. Delete that folder manually only if you want to erase all local data.

## Trying an update locally (Windows)

To check the update path before a release (back up `%UserProfile%\JustMakeAwsomeCv` first if you have real data there):

```powershell
$feed = "$env:TEMP\jmac-feed"
Remove-Item $feed -Recurse -Force -ErrorAction SilentlyContinue   # a fresh feed: vpk reads what is already there
foreach ($v in "0.1.0", "0.1.1") {
  powershell -File .github/scripts/desktop-release.ps1 -Version $v -OutputDir $feed -PublishDir "$env:TEMP\jmac-publish-$v" -UpdateUrl $feed
  if ($v -eq "0.1.0") { Copy-Item "$feed\JustMakeAwsomeCv-win-Setup.exe" "$env:TEMP\jmac-setup-0.1.0.exe" }
}
```

Run `jmac-setup-0.1.0.exe`. The app starts as 0.1.0, downloads 0.1.1 from the local feed folder, stops the local API when applying the update, and runs 0.1.1 after the restart. Velopack's own log is `%LocalAppData%\velopack\velopack_JustMakeAwsomeCv.log`. Uninstall the test with `%LocalAppData%\JustMakeAwsomeCv\Update.exe uninstall` (the data folder is kept).
