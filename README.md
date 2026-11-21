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

Early development: API with the core data model; the guest-mode CV editor (41 templates, live A4 preview, PDF via print, JSON import/export, works offline); signed-in CVs in the cloud (version history, main PL/EN CVs, moving guest CVs to the account); job offers (table, Kanban board, duplicate detection, stages and timeline, files stored in Blob Storage) and recruitment statistics; the profile library (skills from the technology catalogue, positions with separate bullets, projects with their elements, certificates, education, languages, import from a CVMaker file); AI that fills in a new offer from its pasted text (Gemini API free tier, with per-model and per-user daily limits and a result cache); CV tailoring to an offer: AI chooses facts from the profile library (checked on the server), the offer page shows the match score, warnings and the changes against the base CV section by section, and the chosen versions are saved as a new CV; the browser extension that saves offers from JustJoinIT, theprotocol.it, OLX, praca.pl and LinkedIn.

## Development

Requirements: .NET SDK 10.0.401+, Node.js 26, pnpm 12, Docker (for SQL Server and integration tests).

```bash
pnpm install
dotnet run --project src/backend/Jmac.AppHost
```

The Aspire AppHost starts SQL Server 2025, Azurite, the API and the web app, and opens the Aspire dashboard. Locally the API runs in the Development environment, where the web app offers a **development sign-in** (any e-mail address, no identity provider needed); deployed builds sign in through Microsoft Entra External ID.

| Task | Command |
|---|---|
| .NET build | `dotnet build JustMakeAwsomeCv.slnx` |
| .NET tests (integration tests need Docker) | `dotnet test --solution JustMakeAwsomeCv.slnx` |
| .NET formatting | `dotnet format JustMakeAwsomeCv.slnx` |
| Web typecheck, lint, tests, build | `pnpm turbo run typecheck lint test build` |
| Browser tests: editor E2E, accessibility, visual regression (uses the installed Chrome) | `pnpm --filter @jmac/web test:e2e` |
| Signed-in browser tests against a running API (Development environment) | `E2E_API_URL=http://localhost:5180 pnpm --filter @jmac/web test:e2e account offers profile tailor` |
| Regenerate the API client after changing endpoints | `dotnet build src/backend/Jmac.Api` (writes `packages/api-client/openapi.json`), then `pnpm --filter @jmac/api-client build` |
| Browser extension: build (load `apps/extension/.output/chrome-mv3` unpacked) | `pnpm --filter @jmac/extension build` |
| Browser extension E2E (Playwright's Chromium with the extension loaded) | `pnpm --filter @jmac/extension test:e2e` |
| Web formatting | `pnpm format` |

### AI

Locally the API answers AI requests with a built-in **development stand-in** (no key, no external call). To use the Gemini API instead, store a free-tier key from Google AI Studio in the API's user secrets:

```bash
dotnet user-secrets --project src/backend/Jmac.Api set "Ai:Gemini:ApiKey" "<key>"
dotnet user-secrets --project src/backend/Jmac.Api set "Ai:Extraction:Provider" "Gemini"
```

Providers, models and their free-tier limits live only in the `Ai` configuration section (`appsettings.json`); `Ai:Enabled` switches every AI feature off at once.

## Repository layout

| Path | Contents |
|---|---|
| `apps/web` | React SPA (Vite, TanStack Router, Zustand, i18next, PWA) |
| `apps/extension` | Browser extension (WXT, Manifest V3, React): save button on offer pages, side panel form, offline queue |
| `packages/cv-engine` | CV data model (CVMaker JSON schema), 41 templates and A4 pagination shared by the editor and the PDF renderer |
| `packages/api-client` | Typed API client generated from the API's OpenAPI document |
| `packages/offer-url` | Job offer URL normalization (portal, posting ID, canonical URL), the same rules as the API |
| `packages/job-adapters` | Reads the offer open on OLX, JustJoinIT, theprotocol.it, praca.pl and LinkedIn (for the browser extension) |
| `src/backend` | API (`Jmac.Api`), shared kernel, infrastructure, Aspire service defaults and AppHost |
| `tests` | Unit, architecture and integration tests (xUnit v3, Testcontainers) |
| `infra` | Bicep templates for Azure |
| `docs/setup` | One-time setup guides |

## Deployment

See [docs/setup/azure.md](docs/setup/azure.md).
