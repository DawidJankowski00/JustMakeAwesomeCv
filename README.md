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

Early development: API with the core data model, and the guest-mode CV editor (41 templates, live A4 preview, PDF via print, JSON import/export, works offline).

## Development

Requirements: .NET SDK 10.0.401+, Node.js 26, pnpm 12, Docker (for SQL Server and integration tests).

```bash
pnpm install
dotnet run --project src/backend/Jmac.AppHost
```

The Aspire AppHost starts SQL Server 2025, the API and the web app, and opens the Aspire dashboard.

| Task | Command |
|---|---|
| .NET build | `dotnet build JustMakeAwsomeCv.slnx` |
| .NET tests (integration tests need Docker) | `dotnet test --solution JustMakeAwsomeCv.slnx` |
| .NET formatting | `dotnet format JustMakeAwsomeCv.slnx` |
| Web typecheck, lint, tests, build | `pnpm turbo run typecheck lint test build` |
| Browser tests: editor E2E, accessibility, visual regression (uses the installed Chrome) | `pnpm --filter @jmac/web test:e2e` |
| Web formatting | `pnpm format` |

## Repository layout

| Path | Contents |
|---|---|
| `apps/web` | React SPA (Vite, TanStack Router, Zustand, i18next, PWA) |
| `packages/cv-engine` | CV data model (CVMaker JSON schema), 41 templates and A4 pagination shared by the editor and the PDF renderer |
| `src/backend` | API (`Jmac.Api`), shared kernel, infrastructure, Aspire service defaults and AppHost |
| `tests` | Unit, architecture and integration tests (xUnit v3, Testcontainers) |
| `infra` | Bicep templates for Azure |
| `docs/setup` | One-time setup guides |

## Deployment

See [docs/setup/azure.md](docs/setup/azure.md).
