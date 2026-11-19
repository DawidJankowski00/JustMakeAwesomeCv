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

Early development — no code yet.
