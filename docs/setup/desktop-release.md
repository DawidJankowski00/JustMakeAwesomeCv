# Desktop app releases

The **Desktop release** workflow (`.github/workflows/desktop-release.yml`) builds the Windows and macOS installers with [Velopack](https://velopack.io) and publishes them as a GitHub release. The installed apps update themselves from that release. For how the app looks to its users, see the [user guide](../desktop/user-guide.md).

## One-time setup

### 1. Desktop app registration (sign-in)

In the Entra External ID tenant (see [Azure setup](azure.md), step 2), register the **desktop** app:

1. Add a new registration (a public client: the app has no secret), then **Authentication → Add a platform → Mobile and desktop applications**, with the redirect URI `http://localhost`. MSAL opens the system browser and listens on a loopback port.
2. Under **API permissions**, add the API scopes (`api://jmac/...`), the same ones the web app uses.

### 2. Where releases go

The installed app downloads updates without a token, so the update feed must be **public**. This repository is private, so either:

- **Updates on (recommended):** create a public repository for releases only (for example `jmac-releases`, with a README and nothing else). Then create a fine-grained personal access token with **Contents: read and write** on that repository only, and set:

  ```bash
  gh variable set DESKTOP_RELEASES_REPO --body <owner>/jmac-releases
  gh secret set DESKTOP_RELEASES_TOKEN
  ```

  The workflow uploads the installers and the update feed there, and the apps it builds check `https://github.com/<owner>/jmac-releases` for updates.

- **No updates:** leave `DESKTOP_RELEASES_REPO` unset. The release goes to this private repository, where only you can download the installers, and the apps have no update address. In **Settings → Updates**, they say to download new versions by hand.

The app also accepts an https folder (any static host, such as an Azure Blob container with public read access) as its update address, with the files `vpk pack` writes. The workflow does not upload there.

### 3. Build settings

```bash
gh variable set DESKTOP_API_URL --body https://<api-fqdn>/
gh variable set DESKTOP_WEB_URL --body https://<static-web-app-url>/   # optional: defaults to the API's address
gh variable set AUTH_DESKTOP_CLIENT_ID --body <client ID of the desktop app registration>
```

`AUTH_AUTHORITY` and `AUTH_WEB_SCOPES` are shared with the web app (see [Azure setup](azure.md), step 6). `.github/scripts/desktop-build-settings.mjs` writes these values into the app's embedded `appsettings.json` at build time. They are public values, not secrets. A tagged release fails if the API address or the Microsoft sign-in is missing, because a release build has no development sign-in.

## Releasing a version

```bash
git tag desktop-v0.2.0
git push origin desktop-v0.2.0
```

The workflow:

1. Builds the Windows app self-contained (.NET and the Windows App SDK included) on `windows-latest`, and the Mac Catalyst app for Apple silicon and Intel on `macos-latest`.
2. Downloads the previous release, so that `vpk pack` can make a **delta** package (an update of a few hundred kilobytes instead of the whole app).
3. Packages each system: `JustMakeAwsomeCv-win-Setup.exe`, `JustMakeAwsomeCv-win-Portable.zip`, `JustMakeAwsomeCv-osx-Setup.pkg`, `JustMakeAwsomeCv-osx-Portable.zip`, the full and delta packages and the `releases.<channel>.json` feeds.
4. Publishes one release, **Desktop 0.2.0**, with both systems' files. A version with a suffix (`desktop-v0.3.0-beta.1`) is published as a pre-release, and the apps do not take it as an update.

**Actions → Desktop release → Run workflow** with a version only builds the packages, as a workflow artifact. Nothing is published and no repository variables are required. Use it to try the build.

The version is `major.minor.patch` (and optionally a `-suffix`). Windows and macOS show the numbers only, and the build number is the workflow's run number.

## Code signing

The packages are not signed:

- **Windows:** SmartScreen warns the first time ("More info → Run anyway"). To remove the warning, use Azure Trusted Signing (about 10 USD a month): pass `--azureTrustedSignFile` to `vpk pack`.
- **macOS:** Gatekeeper blocks the first start ("Open Anyway" in Privacy & Security). To remove the warning, use an Apple Developer ID (99 USD a year) with notarization: pass `--signAppIdentity`, `--signInstallIdentity` and `--notaryProfile` to `vpk pack`, on a runner with the certificates in a keychain.

The macOS app is not sandboxed, because Velopack's updater replaces the app bundle and does not support the App Sandbox. A Mac App Store build would need the sandbox and the Store's own updates instead.

## Building a Windows release locally

To build the Windows installer locally without GitHub Actions, run `.github/scripts/desktop-release.ps1` from PowerShell:

```powershell
powershell -File .github/scripts/desktop-release.ps1 -Version 0.2.0
```

The script publishes all three components with the same `-p:Version` (so the desktop app and the local API report matching versions) into `artifacts/publish/` and packs them with Velopack into `artifacts/releases/` (`artifacts/` is git-ignored, so the build output stays outside git):

- the desktop app (`Jmac.Desktop.exe`, self-contained with .NET and the Windows App SDK),
- the local API and web app (`api/Jmac.Api.exe` + `api/wwwroot/`),
- the MCP server (`mcp/Jmac.Mcp.exe`, which the desktop app copies into the user's data folder on start).

If `artifacts/releases/` already contains the previous version, `vpk pack` also produces a small delta package (`JustMakeAwsomeCv-<version>-delta.nupkg`).

## Data folder, updates and uninstall

Velopack installs the application under `%LocalAppData%\JustMakeAwsomeCv` and replaces only that folder during updates. User data — the desktop SQLite database, the local API database (`server/jmac.db`), uploaded files (`server/files/`), keys, backups, logs and the installed MCP server — lives separately in `%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data`.

- **Updates:** clicking **Restart now** (or restarting the app when an update is pending) stops the local API gracefully before Velopack swaps the version folder, then starts the new version. User data is never touched.
- **Uninstall:** running **Uninstall** from Windows Settings (or `%LocalAppData%\JustMakeAwsomeCv\Update.exe uninstall`) stops the local API and removes only the installation folder (`%LocalAppData%\JustMakeAwsomeCv`). **The data folder (`%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data`) is kept**, so reinstalling or upgrading later preserves all offers, CVs, files and settings. Delete that folder manually only if you want to erase all local data.

## Trying an update locally (Windows)

To check the update path before a release (back up `%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data` first if you have real data there):

```powershell
$feed = "$env:TEMP\jmac-feed"
Remove-Item $feed -Recurse -Force -ErrorAction SilentlyContinue   # a fresh feed: vpk reads what is already there
foreach ($v in "0.1.0", "0.1.1") {
  powershell -File .github/scripts/desktop-release.ps1 -Version $v -OutputDir $feed -PublishDir "$env:TEMP\jmac-publish-$v" -UpdateUrl $feed
  if ($v -eq "0.1.0") { Copy-Item "$feed\JustMakeAwsomeCv-win-Setup.exe" "$env:TEMP\jmac-setup-0.1.0.exe" }
}
```

Run `jmac-setup-0.1.0.exe`. The app starts as 0.1.0, downloads 0.1.1 from the local feed folder, stops the local API when applying the update, and runs 0.1.1 after the restart. Velopack's own log is `%LocalAppData%\velopack\velopack_JustMakeAwsomeCv.log`. Uninstall the test with `%LocalAppData%\JustMakeAwsomeCv\Update.exe uninstall` (the data folder is kept).
