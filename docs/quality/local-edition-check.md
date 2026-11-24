# Local edition — Windows end-to-end verification

Verified on Windows 11 (`win-x64`) against a freshly built Velopack installer (`JustMakeAwsomeCv-win-Setup.exe`, versions `0.2.0` and `0.2.1`, built with `.github/scripts/desktop-release.ps1`, isolated data folder via `JMAC_DATA_DIR`).

## Package sizes (`0.2.0` → `0.2.1`)

| Artifact | Size |
|---|---:|
| `publish/` (total) | 420.03 MB |
| `publish/api/` (single-file compressed API + `wwwroot`) | 64.89 MB |
| `publish/mcp/` (single-file compressed MCP server) | 46.26 MB |
| `JustMakeAwsomeCv-win-Setup.exe` | 229.03 MB |
| `JustMakeAwsomeCv-0.2.1-full.nupkg` / `Portable.zip` | 221.87 MB |
| `JustMakeAwsomeCv-0.2.1-delta.nupkg` | 1.31 MB |

## End-to-end checklist

| # | Area | Status | Evidence / notes |
|---|---|---|---|
| 1 | Install from `Setup.exe` | **Pass** | Silent install into `%LocalAppData%\JustMakeAwsomeCv` succeeded; `current\Jmac.Desktop.exe`, `current\api\Jmac.Api.exe`, `current\api\wwwroot\index.html`, and `current\mcp\Jmac.Mcp.exe` all present with matching version `0.2.0+04c1674…`. |
| 2 | First run & automatic API startup | **Pass** | Launching installed `Jmac.Desktop.exe` automatically started `current\api\Jmac.Api.exe` on `127.0.0.1:47820` (`/health/ready` → HTTP 200, 1 `Jmac.Api` process), created `server/jmac.db` and DPAPI-protected `server/local-client.key`, displayed the first-run page, and completed first-run setup. |
| 3 | Web app served by API & one-time ticket sign-in | **Pass** | `GET /` and `GET /render.html` returned HTTP 200 from the installed API; `POST /api/v1/local/tickets` → `POST /api/v1/local/tickets/exchange` returned HTTP 200 with a browser token accepted by `GET /api/v1/me` (HTTP 200). |
| 4 | Extension pairing & saving an offer | **Pass (API flow)** / **Manual check pending** | `POST /api/v1/local/pairing-codes` → `POST /api/v1/local/pair` (with `chrome-extension://…` origin) returned HTTP 200; saving an offer with the paired extension token (`POST /api/v1/offers`) returned HTTP 201. Interactive Chrome developer-mode load & live portal button click require manual verification in Chrome. |
| 5 | File upload & signed `/storage` download | **Fail (bug found)** | `POST /api/v1/offers/{id}/files/upload-url` returned **HTTP 500** on the installed `Local` API. Root cause: `appsettings.Local.json` does not set `Storage:Provider=Local` (and `LocalStorageOptions.RootPath` is not wired from `Local:DataDirectory` in `Program.cs`), so the `Local` environment falls back to `BlobFileStorage` (Azure Blob Storage) without a connection string and never maps `/api/v1/storage/*`. Tracked as a follow-up fix. |
| 6 | PDF rendering via installed Edge | **Blocked by #5** | The installed-browser CDP renderer is enabled (`PdfRenderer:Mode=InstalledBrowser` in `appsettings.Local.json`), but saving the rendered PDF depends on `IFileStorage` (broken in `Local` until issue #5 is fixed). |
| 7 | MCP server (`Jmac.Mcp.exe`) | **Pass (stdio)** / **Manual check pending** | Installed `current\mcp\Jmac.Mcp.exe --data-dir <dir>` answered JSON-RPC `initialize` cleanly over stdio (`id: 1`). Interactive invocation from Claude Code CLI (and verifying background sync timing between desktop and MCP) requires manual verification by the owner. |
| 8 | Quit & clean shutdown | **Pass** | Closing `Jmac.Desktop.exe` stopped `Jmac.Api.exe` cleanly (`0` `Jmac.Api` processes left running). |
| 9 | Update `0.2.0` → `0.2.1` from local feed | **Pass** | Staging `0.2.1` in `packages/` and starting `0.2.0` stopped the `0.2.0` API, upgraded `current/` to `0.2.1`, started the `0.2.1` API automatically (`/health/ready` → HTTP 200), and preserved the previously saved offer (`GET /api/v1/offers`). |
| 10 | Uninstall keeps user data | **Pass** | Running `Update.exe uninstall --silent` removed `current/`, left `0` `Jmac.Api` processes, and preserved `<data>\server\jmac.db`. |

## Issues found

1. **`Local` environment falls back to Azure `BlobFileStorage` instead of `LocalFileStorage`** (`src/backend/Jmac.Api/appsettings.Local.json`, `src/backend/Jmac.Api/Program.cs`):
   - `FileStorageExtensions.IsLocalStorage` checks `Storage:Provider == "Local"`, which is missing from `appsettings.Local.json`.
   - When `Jmac.Api.exe` starts with only `ASPNETCORE_ENVIRONMENT=Local` and `Local__DataDirectory`, `localStorage` evaluates to `false`, registering `BlobFileStorage` instead of `LocalFileStorage` and skipping `api.MapLocalStorageEndpoints()`.
   - Impact: offer file uploads and CV PDF rendering both fail with HTTP 500 in the packaged local edition.
   - Fix needed: default `Storage:Provider` to `Local` in `appsettings.Local.json` (or when `builder.Environment.IsLocal()`), resolve `LocalStorageOptions.RootPath` from `Local:DataDirectory` (`server/files`) when `Storage:RootPath` is unset, and add an integration test that boots the API in `Local` with only `Local:DataDirectory` (no `Storage:*` overrides) and exercises file upload/download and PDF generation.

## Not verified automatically (owner manual steps)

- Loading the unpacked extension in Chrome (`chrome://extensions` → Developer mode → Load unpacked) and clicking **Save to JustMakeAwsomeCv** on a live job portal page.
- Connecting the installed `Jmac.Mcp.exe` to Claude Code CLI and running an interactive offer search / CV query.
- Clicking **Open web app** from the Windows system tray menu in an interactive desktop session and verifying the browser opens signed in.
