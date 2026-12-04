# JustMakeAwsomeCv

A local-first job search platform for software developers: a CV generator (successor of **CVMaker**) combined with a database of job offers and recruitment stages (successor of **Offers_administrator**), a .NET desktop app, a Chrome extension for saving offers, optional AI that extracts offers and tailors a CV to an offer, and a local MCP server for Claude.

Everything runs on your computer with **one desktop app installer** — no Azure, no cloud account and no external database. All data lives in your local data folder and survives restarts, updates and reinstalls. Everything except the AI features works completely offline.

## Components

| Component | Technology | Summary |
|---|---|---|
| Desktop application | .NET 10 + .NET MAUI (Windows, macOS) | Main app and tray host: starts, watches and stops the local API; offline-first offer list and Kanban board, per-offer folders (`CV`, `Recruitment tasks`, `Correspondence`, `Notes`, `Other`), reminders, Offers_administrator import, backups, and optional local AI via Claude Code. |
| Local API | .NET 10, ASP.NET Core Minimal APIs, EF Core | Runs as a background child process bound to `127.0.0.1` only (default port `47820`). Serves the web app, stores files locally with signed URLs, renders CV PDFs through the installed Microsoft Edge or Google Chrome, and handles offline sync. |
| Database | SQLite (WAL mode) | Single local database (`server/jmac.db`) for profile, CVs, offers, stages, files metadata and sync feed; automatic daily backups and a backup before every migration. |
| Web application | React 19 + TypeScript (Vite) | Served directly by the local API. Full CV editor with 41 templates, live A4 preview, PDF/JSON export (also in guest mode), versioned CVs, profile library, job offers (table, board, duplicate detection, files), AI CV tailoring, statistics, and Gemini API key settings. |
| Browser extension | WXT (Manifest V3) + React | Shipped unpacked with the desktop app. "Save offer" button on JustJoinIT, theprotocol.it, OLX, praca.pl and LinkedIn, with an "already saved" badge and offline queue; paired once with an 8-character code. |
| MCP server | .NET 10, MCP C# SDK | Local stdio server giving Claude Code and Claude Desktop read (and opt-in write) access to offers, offer files, profile and CVs; syncs with the local API using the local computer key. |
| AI (optional) | Gemini API (user's own key) via `Microsoft.Extensions.AI` or local Claude Code | Offer extraction, match score and CV tailoring that only selects existing facts from your profile library. |

## User guides

- [Desktop app](docs/desktop/user-guide.md): install, first run, tray icon, offers, folders, backups, data folder, AI key and the MCP server for Claude
- [Web app](docs/web/user-guide.md): opening from the desktop app, guest mode, CVs, profile library, offers, CV tailoring, statistics and AI settings
- [Browser extension](docs/extension/user-guide.md): installing unpacked from the desktop app, pairing with a code and saving offers from job portals
- [Desktop packaging and releases](docs/setup/desktop-release.md): building the Windows installer locally with Velopack and testing updates

## Status

The local edition is feature-complete for daily use on Windows (with macOS support in the codebase):

- **All-in-one desktop host:** installs as one Velopack package containing the desktop app, the self-contained local API (`Jmac.Api`), the built web app (`wwwroot`), the local MCP server (`Jmac.Mcp`) and the unpacked browser extension. Closing the window keeps the app in the system tray so the web app and browser extension stay connected; **Quit** stops both cleanly.
- **Local persistence & backups:** SQLite in WAL mode under the user's data folder, Polish-aware diacritic-insensitive search, automatic daily backups (last 7 kept) plus a backup before every migration, and manual **Back up now** / **Restore selected backup** in Settings. Uninstalling the app never deletes user data.
- **Local security:** Kestrel binds `127.0.0.1` only, enforces a loopback `Host` header allowlist, refuses foreign `Origin` headers, uses bearer tokens only (no cookies) and protects the signing key, local client key and Gemini API key with OS Data Protection (DPAPI on Windows, Keychain on macOS).
- **CVs & PDF:** 41 templates, live A4 preview, version history, main PL/EN CVs, JSON import/export (CVMaker compatible) and local server-side PDF rendering using the installed Microsoft Edge or Google Chrome over Chrome DevTools Protocol (no bundled Chromium download).
- **Offers & files:** table and Kanban board, duplicate detection, stage timeline, follow-up and custom date reminders (Windows notifications), per-offer folders synced with local API storage, and idempotent import from Offers_administrator.
- **AI & MCP:** offer extraction and CV tailoring powered by your own Gemini API key (free tier) or local Claude Code (for desktop offer extraction and describing GitHub projects); server-side validation ensures tailored CVs never invent facts outside the profile library; local MCP server with read tools, opt-in non-destructive write tools and a call log.

## Development

Requirements: .NET SDK 10.0.401+, Node.js 26, pnpm 12. No Docker or cloud account is required for the local edition.

```bash
pnpm install
pnpm --filter @jmac/web build:local
dotnet run --project src/backend/Jmac.Api --no-launch-profile -- --environment Local --Local:DataDirectory .dev-data --WebApp:RootPath apps/web/dist-local
```

The local API starts on `http://127.0.0.1:47820` using SQLite, local file storage in `.dev-data` (keeping your installed app's real data folder untouched — set `JMAC_DATA_DIR` for the desktop app the same way), and serves the local-edition web app (`apps/web/dist-local`). To produce a self-contained publish with `wwwroot` bundled in the output directory, run `dotnet publish src/backend/Jmac.Api -c Release -p:IncludeWebApp=true`. For hot-reload frontend development, run Vite (`pnpm --filter @jmac/web dev`).

| Task | Command |
|---|---|
| .NET build (Release) | `dotnet build -c Release JustMakeAwsomeCv.slnx` |
| .NET formatting check | `dotnet format --verify-no-changes JustMakeAwsomeCv.slnx` |
| .NET tests (throttled parallelism) | `dotnet test -c Release --max-parallel-test-modules 3` |
| Web, extension and shared packages (build, test, lint) | `pnpm turbo run build test lint` |
| Web formatting | `pnpm format` |
| Regenerate the typed API client after endpoint changes | `dotnet build src/backend/Jmac.Api` (writes `packages/api-client/openapi.json`), then `pnpm --filter @jmac/api-client build` |
| Browser extension: build local flavour | `pnpm --filter @jmac/extension build:local` |
| Browser extension: E2E tests | `pnpm --filter @jmac/extension test:e2e` |
| Desktop app: build (Windows; requires `dotnet workload install maui-windows`) | `dotnet build src/desktop/Jmac.Desktop.slnx` |
| Desktop app: run against the local API | `dotnet run --project src/desktop/Jmac.Desktop` |
| Package Windows installer locally (API + web + MCP + extension + Velopack) | `powershell -File .github/scripts/desktop-release.ps1 -Version 0.2.0` |
| Publish a built Windows release to the public releases repository (the apps update from there) | `powershell -File .github/scripts/desktop-publish.ps1 -Version 0.2.0 -NotesFile <notes.md>` |
| AI evaluation set against real Gemini API (~95 free-tier requests) | `JMAC_EVALUATION_GEMINI_API_KEY=<key> dotnet test --project tests/Jmac.Api.IntegrationTests -- --filter-class Jmac.Api.IntegrationTests.AiEvaluationLiveTests` |
| MCP server: build and register in Claude Code (dev build) | `dotnet build src/mcp/Jmac.Mcp` and `claude mcp add --scope user jmac -- dotnet <repository>/src/mcp/Jmac.Mcp/bin/Debug/net10.0/Jmac.Mcp.dll` |

### AI configuration

In the installed local edition, enter your own free-tier Gemini API key (from Google AI Studio) in **Settings → AI** in either the desktop app or the web app. The key is stored encrypted with DPAPI (Windows) or Keychain (macOS) in the local data folder and is never logged or returned by any endpoint.

For local development without a key, the `Development` environment uses a built-in stand-in responder (no external calls). Providers, model IDs and rate-limit settings live in `appsettings.Local.json` (with an optional override file in `<data folder>/server/`). Setting `Ai:Enabled` to `false` disables all AI features at once.

**Evaluation set:** `tests/fixtures/ai-evaluation` holds anonymized real job offers with expected extractions, and repositories with the technologies a description must find and the words it must not contain. Any model or prompt change must pass the evaluation set (at least 95% field accuracy and zero invented technologies outside the profile).

## Repository layout

| Path | Contents |
|---|---|
| `apps/web` | React SPA (Vite, TanStack Router, Zustand, i18next, PWA) |
| `apps/extension` | Browser extension (WXT, Manifest V3, React): save button on offer pages, side panel form, offline queue, local pairing |
| `packages/cv-engine` | CV data model (CVMaker JSON schema), 41 templates and A4 pagination shared by the editor and PDF rendering |
| `packages/api-client` | Typed API client generated from the API's OpenAPI document |
| `packages/offer-url` | Job offer URL normalization (portal, posting ID, canonical URL), matching the API rules |
| `packages/job-adapters` | Reads the open job offer on OLX, JustJoinIT, theprotocol.it, praca.pl and LinkedIn |
| `src/desktop` | Desktop app: `Jmac.Desktop` (.NET MAUI, Windows and macOS), `Jmac.Desktop.Core` (ViewModels and services, no MAUI) and `Jmac.Desktop.Infrastructure` (local SQLite, API host supervisor, sync, local auth) |
| `src/mcp` | Local MCP server: `Jmac.Mcp` (stdio host over the desktop app's data) and `Jmac.Mcp.Tools` (tools, prompts and resources) |
| `src/backend` | Local API (`Jmac.Api`, including headless Edge/Chrome PDF renderer), modules (`Identity`, `Offers`, `Profile`, `Cv`, `Sync`, `Ai`), shared kernel and infrastructure |
| `tests` | Unit, architecture and integration tests (xUnit v3, real SQLite files); `tests/fixtures` holds the CVMaker sample, URL cases and AI evaluation set |
| `docs` | User guides (`docs/desktop`, `docs/web`, `docs/extension`), packaging guide (`docs/setup/desktop-release.md`) and quality/security checklists |
