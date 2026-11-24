# JustMakeAwsomeCv

A platform for software developers looking for a job: a CV generator (successor of **CVMaker**) combined with a database of job offers and recruitment stages (successor of **Offers_administrator**), with a .NET desktop app, a Chrome extension for saving offers, AI that tailors a CV to an offer, and an MCP server for Claude.

## Components

| Component | Technology | Summary |
|---|---|---|
| Web application | React 19 + TypeScript (Vite), Azure Static Web Apps | Guest mode: full CV editor with 41 templates, live A4 preview, PDF/JSON export. Signed-in: cloud CVs with versions, profile library, offers (list, Kanban, duplicate detection, stages, files), AI, statistics. |
| API | .NET 10, ASP.NET Core Minimal APIs, EF Core, Azure Container Apps | Modular monolith shared by all clients; AI module; offline sync. |
| Database | Azure SQL Database (free offer) | Profile, CVs, offers, stages, files metadata; row-level security; duplicate detection. |
| Desktop application | .NET 10 + .NET MAUI (Windows, macOS) | Offers_administrator successor: offline-first, per-offer folders (CV, recruitment tasks, correspondence, notes) synced with the cloud, optional local AI through Claude Code. |
| Chrome extension | WXT (Manifest V3) + React | "Save offer" button on OLX, JustJoinIT, theprotocol.it, praca.pl and LinkedIn, with an "already saved" badge. |
| MCP server | .NET 10, MCP C# SDK | Gives Claude Desktop / Claude Code access to offers, the profile and offer files. |
| AI | Gemini API (free tier) behind `Microsoft.Extensions.AI` | Offer extraction, match score and CV tailoring that only selects facts from the user's profile. |

## Status

Early development: API with the core data model; the guest-mode CV editor (41 templates, live A4 preview, PDF via print, JSON import/export, works offline); signed-in CVs in the cloud (version history, main PL/EN CVs, moving guest CVs to the account); job offers (table, Kanban board, duplicate detection, stages and timeline, files stored in Blob Storage) and recruitment statistics; the profile library (skills from the technology catalogue, positions with separate bullets, projects with their elements, certificates, education, languages, import from a CVMaker file); AI that fills in a new offer from its pasted text (Gemini API free tier, with per-model and per-user daily limits and a result cache); CV tailoring to an offer: AI chooses facts from the profile library (checked on the server), the offer page shows the match score, warnings and the changes against the base CV section by section, and the chosen versions are saved as a new CV; an AI evaluation set of real job offers (anonymized) that every prompt or model change is measured against; server-side PDFs of CV versions (headless Chromium with the same templates as the preview); the browser extension that saves offers from JustJoinIT, theprotocol.it, OLX, praca.pl and LinkedIn; the desktop app (sign-in, the offer list with search, filters, sorting and details kept for offline reading, stage changes, new offers with live duplicate detection, light and dark theme, Polish and English), which works offline: new offers and stage changes are saved on the computer at once and synced in the background (changes waiting are sent in order and safe to retry, the later stage change wins, then only what changed on the server is pulled); each offer has its folder on disk (CV, recruitment tasks, correspondence, notes, other and custom folders) whose files are synced with the cloud: added, changed and deleted files on either side, conflicts kept as two versions, deleted files moved to the recycle bin, folders that stay only on the computer; main PL/EN CVs (choose the main CV per language, open the PDF of any version, add the main CV to an offer's CV folder); and an import of the previous Offers_administrator app (offer folders with info.txt in both of its formats, their files and CVMaker CVs, the old main CV PDFs), safe to run again; a stage board with drag and drop, reminders to follow up on offers without news (on Windows also as a system notification that opens the offer), the match of an offer with a link to tailoring the CV in the web app, a command palette (Ctrl+K) and a tray icon on Windows that starts a new offer from a copied link or offer text; filling in a new offer from its pasted text in the desktop app, with the server's AI or, optionally, Claude Code on the user's own computer (run without tools in an empty folder, its answer checked on the server by the same rules as the server's AI, without using the daily limit); installers for Windows and macOS (Velopack) built and published on a `desktop-v*` tag, and the installed app updates itself in the background (delta packages, applied at the next start or with "Restart now"); see the [desktop user guide](docs/desktop/user-guide.md) and [desktop releases](docs/setup/desktop-release.md); a local MCP server for Claude Code and Claude Desktop with read tools over the desktop app's data (search offers, an offer with its description, duplicate check, recruitment statistics, an offer's files and their text from PDF, DOCX and text files), offline, files only by id inside the working folder, offer and file text marked as untrusted data; and, once the user allows changes in the desktop app's settings, write tools (save a new offer with a duplicate check, change a stage, save a text file in an offer's folder without ever overwriting) that are saved on the computer and synced with the account, with limits per session and per minute and a log of every call (without content) shown in the settings; the server uses the desktop app's sign-in and syncs by itself while the user is signed in there, also with the app closed (the app and the server never sync at once and take turns on the local data); Claude can also add a note to an offer (after the notes, never changing them) or a reminder for a day (the desktop app lists them in the offer's details, marks them done and tells about them with a notification) and read the profile library and the CVs from the account (without contact data or the photo); ready-made scenarios (prompts: prepare for an interview, follow up, a cover letter, analyse an offer, the weekly summary) in the app's language; the Windows release carries the server as one self-contained program, which the app installs outside its version folder, and **Settings → Claude** copies the command for Claude Code or adds the server to Claude Desktop as an extension (`.mcpb`).

## User guides

- [Web app](docs/web/user-guide.md): CVs, the profile library, offers, CV tailoring and statistics
- [Desktop app](docs/desktop/user-guide.md): offline offers with their folders, sync and the MCP server for Claude
- [Browser extension](docs/extension/user-guide.md): saving offers from job portals

## Development

Requirements: .NET SDK 10.0.401+, Node.js 26, pnpm 12, Docker (for SQL Server and integration tests).

```bash
pnpm install
dotnet run --project src/backend/Jmac.AppHost
```

The Aspire AppHost starts SQL Server 2025, Azurite, the API, the PDF renderer and the web app, and opens the Aspire dashboard. The PDF renderer prints with the built web app: run `pnpm turbo run build --filter @jmac/web` once (and after changing templates) and install its browser with `dotnet src/backend/Jmac.PdfRenderer/bin/Debug/net10.0/Jmac.PdfRenderer.dll --install-browser` after the first build. Locally the API runs in the Development environment, where the web app offers a **development sign-in** (any e-mail address, no identity provider needed); deployed builds sign in through Microsoft Entra External ID.

| Task | Command |
|---|---|
| .NET build | `dotnet build JustMakeAwsomeCv.slnx` |
| .NET tests (integration tests need Docker; the PDF renderer tests need the built web app and the renderer's browser, see above) | `dotnet test --solution JustMakeAwsomeCv.slnx` |
| AI evaluation set against the real Gemini API (a free-tier key; about 90 requests) | `JMAC_EVALUATION_GEMINI_API_KEY=<key> dotnet test --project tests/Jmac.Api.IntegrationTests -- --filter-class Jmac.Api.IntegrationTests.AiEvaluationLiveTests` |
| .NET formatting | `dotnet format JustMakeAwsomeCv.slnx` |
| Web typecheck, lint, tests, build | `pnpm turbo run typecheck lint test build` |
| Browser tests: editor E2E, accessibility, visual regression (uses the installed Chrome) | `pnpm --filter @jmac/web test:e2e` |
| Signed-in browser tests against a running API (Development environment) | `E2E_API_URL=http://localhost:5180 pnpm --filter @jmac/web test:e2e account offers profile tailor` |
| Regenerate the API client after changing endpoints | `dotnet build src/backend/Jmac.Api` (writes `packages/api-client/openapi.json`), then `pnpm --filter @jmac/api-client build` |
| Browser extension: build (load `apps/extension/.output/chrome-mv3` unpacked) | `pnpm --filter @jmac/extension build` |
| Browser extension E2E (Playwright's Chromium with the extension loaded) | `pnpm --filter @jmac/extension test:e2e` |
| Web formatting | `pnpm format` |
| Desktop app: build and check formatting (Windows; needs the MAUI workload: `dotnet workload install maui-windows`) | `dotnet build src/desktop/Jmac.Desktop.slnx` and `dotnet format src/desktop/Jmac.Desktop.slnx` |
| Desktop app: run against the local API (start the AppHost first; debug builds offer the development sign-in) | `dotnet run --project src/desktop/Jmac.Desktop` |
| Desktop app: release (installers and update feed through the **Desktop release** workflow) | `git tag desktop-v<version>` and `git push origin desktop-v<version>` |
| MCP server: build, then add it to Claude Code (it reads the desktop app's data; `--data-dir <folder>` for another data folder). The installed app has it already: **Settings → Claude** copies the command and adds it to Claude Desktop | `dotnet build src/mcp/Jmac.Mcp` and `claude mcp add --scope user jmac -- dotnet <repository>/src/mcp/Jmac.Mcp/bin/Debug/net10.0/Jmac.Mcp.dll` |

### AI

Locally the API answers AI requests with a built-in **development stand-in** (no key, no external call). To use the Gemini API instead, store a free-tier key from Google AI Studio in the API's user secrets:

```bash
dotnet user-secrets --project src/backend/Jmac.Api set "Ai:Gemini:ApiKey" "<key>"
dotnet user-secrets --project src/backend/Jmac.Api set "Ai:Extraction:Provider" "Gemini"
```

Providers, models and their free-tier limits live only in the `Ai` configuration section (`appsettings.json`); `Ai:Enabled` switches every AI feature off at once.

**Evaluation set.** `tests/fixtures/ai-evaluation` holds real job offers (employer names, addresses, links and contacts removed or replaced) with the expected extraction. A run reads every offer through the API with the configured models, saves it and tailors the sample profile to it, then scores the result: at least 95% correct extraction fields, the key skills found, skills that the offer really names, and no technology outside the profile in a tailored CV. The **AI evaluation** workflow runs it nightly, on changes to prompts, AI code or configuration (the report is posted to the pull request), and on demand; it needs the `GEMINI_EVALUATION_API_KEY` secret, a free-tier key of a separate AI Studio project. A provider or model switch must pass it first.

## Repository layout

| Path | Contents |
|---|---|
| `apps/web` | React SPA (Vite, TanStack Router, Zustand, i18next, PWA) |
| `apps/extension` | Browser extension (WXT, Manifest V3, React): save button on offer pages, side panel form, offline queue |
| `packages/cv-engine` | CV data model (CVMaker JSON schema), 41 templates and A4 pagination shared by the editor and the PDF renderer |
| `packages/api-client` | Typed API client generated from the API's OpenAPI document |
| `packages/offer-url` | Job offer URL normalization (portal, posting ID, canonical URL), the same rules as the API |
| `packages/job-adapters` | Reads the offer open on OLX, JustJoinIT, theprotocol.it, praca.pl and LinkedIn (for the browser extension) |
| `src/desktop` | Desktop app: `Jmac.Desktop` (.NET MAUI, Windows and macOS), `Jmac.Desktop.Core` (ViewModels and services, no MAUI) and `Jmac.Desktop.Infrastructure` (local SQLite database, API client, sign-in); `Jmac.Desktop.slnx` builds them with the app |
| `src/mcp` | Local MCP server: `Jmac.Mcp` (stdio host over the desktop app's data) and `Jmac.Mcp.Tools` (tools and resources) |
| `src/backend` | API (`Jmac.Api`), PDF renderer (`Jmac.PdfRenderer`: headless Chromium printing `render.html` of the web app), shared kernel, infrastructure, Aspire service defaults and AppHost |
| `tests` | Unit, architecture and integration tests (xUnit v3, Testcontainers); `tests/fixtures` holds the CVMaker sample, URL cases and the AI evaluation set |
| `infra` | Bicep templates for Azure |
| `docs/setup` | One-time setup guides |

## Deployment

See [docs/setup/azure.md](docs/setup/azure.md).
