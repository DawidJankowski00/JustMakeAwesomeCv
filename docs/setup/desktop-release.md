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

## Checking a release

### The test of the whole update

`WholeUpdateTests` (in `tests/Jmac.Desktop.Infrastructure.IntegrationTests`) goes through an update as a user has it. Run it before every release:

```powershell
dotnet test -c Release --project tests/Jmac.Desktop.Infrastructure.IntegrationTests -- --filter-class Jmac.Desktop.Infrastructure.IntegrationTests.WholeUpdateTests
```

Version N runs with an offer and its file, a CV, settings, a protected key, a signed-in browser and a paired extension. It finds version N+1 in a local feed, downloads it and restarts into it. Then the test checks the version of every part (the same list as in **Settings → Updates**), the served web app, the backup made before the migration, the migrated database, and that the CV, the offer, the files, the settings, the keys and the pairing are all there.

It works in its own temporary folder on its own free port, so it never meets an installed app. Three things differ from a real release:

- both versions are the current build with another version number, and version N gets its older database by taking back one migration;
- the test replaces the app folder itself; in an installed app Velopack's `Update.exe` does it;
- the MCP server and the extension are only installed, not started.

### The test of a CV edited from the chat

`apps/web/e2e/edit-from-chat.spec.ts` starts the packaged local API and MCP server on a free port with a new data folder in the temporary folder, opens **main PL** in the browser and changes it as an MCP client. It checks that the page and **Changes** show each change within 3 seconds, and undoes the changes from the page and from the client. Run it after `desktop-release.ps1`, which leaves both programs in `artifacts/publish`:

```powershell
$env:E2E_PUBLISHED_APP = "$PWD\artifacts\publish"
pnpm --filter @jmac/web exec playwright test edit-from-chat
```

Claude itself is not part of the test: whether it picks the right tool and place is checked by hand below.

### By hand, before publishing

The steps below need an installed app, a real browser or Claude Desktop. Use a Windows account (or a virtual machine) without your own data, install the previous release, then update it from a local feed as in [Trying an update locally](#trying-an-update-locally-windows).

1. In the previous version: add an offer with a file and a CV, connect the extension, add the server to Claude Code and Claude Desktop, and leave the browser and Claude open.
2. **Settings → Updates** finds and downloads the new version; **Desktop app** says it is downloaded. Click **Restart now**: the app comes back by itself.
3. **Versions of all parts** shows the new version for all four parts. **MCP server** may say that Claude still runs the earlier one.
4. Browser: within about 15 minutes, with the extension's popup and side panel closed, its extensions page shows the new version without a click. The extension is still connected and saves an offer.
5. Claude Desktop and Claude Code: close and open both, ask for your offers, then click **Refresh versions**: the note about the earlier server is gone. Claude Desktop did not need the extension again.
6. Editing a CV from the chat, in Claude Code and in Claude Desktop, by the steps of the [user guide](../desktop/user-guide.md#editing-a-cv-from-the-chat): with **Let Claude make changes** off, a change is refused and Claude says where to allow it. Tick it, open **main PL** in the CV creator and ask to change a word of the summary: the page shows it within about 3 seconds, and **Changes** shows it as made by the assistant. Say "undo", make the change again with the arrow in the toolbar, and ask to change a CV by its name.
7. The offer, its file, the CV and the settings are there; **Data folder and backups** lists a backup made before the update when the release has a database migration.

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
