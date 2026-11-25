# Security review against OWASP ASVS 4.0.3 (level 2)

Review of the whole system before release 1.0: the API (`src/backend`), the web app (`apps/web`), the browser extension
(`apps/extension`), the desktop app (`src/desktop`) and the local MCP server (`src/mcp`). Method: reading the code and the
configuration, the automated tests that pin each control, a dependency scan (`dotnet list package --vulnerable
--include-transitive` on both solutions, `pnpm audit --prod`: no known vulnerabilities on 2026-11-23) and a scan of the
repository history for committed keys (none found).

Status: **met**, **partly** (works, with a gap written under Actions), **open** (to do before 1.0), **accepted** (a known
limit kept on purpose, with the reason).

## Summary

| Chapter                       | Status  | Notes                                                                                     |
| ----------------------------- | ------- | ----------------------------------------------------------------------------------------- |
| V1 Architecture               | partly  | Trust boundaries are documented per component; no single threat model document            |
| V2 Authentication             | met     | Entra External ID (MSAL, PKCE); the API validates issuer, audience and lifetime            |
| V3 Session management         | partly  | Stateless bearer tokens; the web app keeps them in `localStorage`                          |
| V4 Access control             | met     | Every query filtered by `UserId` in EF Core and by row-level security in SQL               |
| V5 Validation and encoding    | met     | Validators on every request; offer and file content never rendered as HTML                 |
| V6 Cryptography               | met     | Platform TLS and key stores only; no custom cryptography                                   |
| V7 Errors and logging         | met     | Problem Details without internals; no content, tokens or storage links in logs             |
| V8 Data protection            | partly  | No account deletion yet; the desktop's local copy relies on the operating system account   |
| V9 Communication              | met     | HTTPS only, HSTS outside development                                                       |
| V10 Malicious code            | partly  | Central package versions, actions pinned by SHA, Dependabot; no secret scanning in CI      |
| V11 Business logic            | partly  | AI calls are rate-limited and have a daily quota; the rest of the API has no rate limit    |
| V12 Files and resources       | met     | Uploads through short-lived storage links, size and name limits, paths checked on disk     |
| V13 API                       | met     | JSON only, strict numbers, idempotency keys, ETags, CORS allow-list                        |
| V14 Configuration             | met     | Security headers on the API and the web app; secrets outside the repository               |

## Details

### V1 Architecture

- **Met:** no client talks to the database. The web app, the extension, the desktop app and the MCP server go through the
  API. The desktop app and the MCP server keep a local SQLite copy that they sync.
- **Met:** content from job postings and files is treated as untrusted data everywhere. The MCP server marks it
  `untrustedContent` and its instructions say so, and the server prompts repeat the rule.
- **Partly:** the risks and the trust boundaries are written in the plans per component. A single threat model (data
  flows, STRIDE per boundary) does not exist yet.

### V2 Authentication

- **Met:** sign-in is delegated to Microsoft Entra External ID: MSAL with PKCE in the web app, and the system browser in
  the desktop app. Microsoft's account broker (WAM) is not used, because it does not support External ID.
- **Met:** the API validates JWTs against the configured authority and audience. Inbound claim mapping is off.
- **Met:** the development sign-in exists only in the `Development` environment (`DevelopmentSignIn.IsEnabled`).
- **Met:** the MCP server never signs in or out by itself. It reads the desktop app's cache only where the system
  encrypts that cache (Windows DPAPI, the macOS Keychain); elsewhere the sign-in is off.

### V3 Session management

- **Met:** the API is stateless. Bearer tokens only, no cookies, so CSRF does not apply.
- **Partly (accepted for now):** the web app keeps the MSAL cache in `localStorage`, so a session survives new tabs. An
  XSS bug could read the tokens. The strict content security policy (`script-src 'self'`, no inline scripts) is the
  mitigation. Moving to `sessionStorage` would cost a sign-in per tab: decide before making the app public.

### V4 Access control

- **Met:** every user-owned table has `UserId`. EF Core query filters apply it to every query, and a SQL Server
  row-level security policy applies it again in the database. The policy is rebuilt after every migration, so new tables
  are covered (`RowLevelSecurity`). Tests: `RowLevelSecurityTests`, and a "stranger" case in the endpoint tests.
- **Met:** the MCP server has no delete or send tools. Its writes are off until the user allows them, and are limited to
  5 a minute and 20 a session. Files are reachable only by ID inside the working folder. Links, junctions and folders kept
  only on this computer are refused.

### V5 Validation, sanitization and encoding

- **Met:** FluentValidation on every request DTO, with Problem Details answers. CV content is validated against the
  CVMaker schema. The AI's answers are checked on the server: only IDs from the profile library, and no technology
  outside the profile.
- **Met:** offer and file content is never rendered as raw HTML. The CV templates escape user input (tested for every
  template in `packages/cv-engine`). The web app sets raw HTML in three places only, all with built-in markup and no user
  data: the template miniatures and two translated hints.

### V6 Stored cryptography

- **Met:** no custom cryptography. TLS comes from the platform. The desktop's sign-in cache uses DPAPI or the Keychain.
  File hashes are SHA-256. In Azure, Managed Identity and Container Apps secrets are used.

### V7 Error handling and logging

- **Met:** errors are Problem Details with a code, and never include stack traces (`UseExceptionHandler`).
- **Met:** logs hold no file content, no storage links (the storage HTTP client's logging is off) and no tokens. The MCP
  call log keeps arguments without content: `content`, `description` and `text` are kept as their length only.

### V8 Data protection

- **Met:** API answers are not cached: `Cache-Control: no-store` on `/api` (fixed in this review, `SecurityHeaders`).
- **Met:** the MCP server shares neither contact data nor the photo of a CV, nor its health data (disability fields).
  It shares no links of projects that are not public.
- **Open:** a user cannot delete their account and data (GDPR right to erasure). Needed before the app is public:
  delete all modules' rows and the blobs, then the identity.
- **Accepted:** the desktop's local SQLite copy is not encrypted. It lives in the user's profile folder and relies on the
  operating system account (and BitLocker or FileVault where enabled). Signing out clears it.

### V9 Communication

- **Met:** HTTPS only (Container Apps ingress, Static Web Apps), with HSTS outside development. Storage links are HTTPS
  and short-lived.

### V10 Malicious code

- **Met:** central NuGet package versions and the pnpm lock file. GitHub Actions are pinned by commit SHA. Dependabot is on. New
  dependencies are checked for licence and activity (e.g. Velopack, MCP SDK, PdfPig, H.NotifyIcon: all MIT or Apache-2.0).
- **Partly:** secret scanning with push protection needs GitHub Advanced Security in a private repository. Until then,
  run a local secret scan (gitleaks) before a release.

### V11 Business logic

- **Met:** the AI endpoints are rate-limited per user and have a daily quota. Writes are idempotent. Concurrent changes
  are caught by ETags (412 is never kept for a retried key).
- **Open:** the rest of the API has no rate limit. Add a generous per-user limit (or the ingress's) before going public.

### V12 Files and resources

- **Met:** uploads go straight to Blob Storage through short-lived SAS links issued per file. The size (25 MB) and the
  file names (allowed extensions, no reserved names) are checked on the server. The desktop and the MCP server check every
  path on disk against the working folder and refuse links.
- **Met:** the API reads public repositories from one fixed address (`api.github.com`, HTTPS) and no other: names are
  checked before they become part of it, redirects are not followed, a handler refuses any other host, and answers are
  limited in size. It asks only when the user does, without a token and without cookies.

### V13 API and web service

- **Met:** JSON only, with strict number handling (no quoted numbers), idempotency keys, ETags with `If-Match`, and a
  CORS allow-list of origins with explicit headers.
- **Accepted:** the OpenAPI document is served in every environment. It is the public contract and holds no secrets.

### V14 Configuration

- **Met:** security headers on every API answer: `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`,
  `Content-Security-Policy: default-src 'none'` (fixed in this review, tested by `SecurityHeadersTests`). The web app has
  its own policy in `staticwebapp.config.json` (CSP, `nosniff`, Referrer-Policy, Permissions-Policy).
- **Met:** no secrets in the repository. Local development uses user-secrets and `.env` (ignored); Azure uses Managed
  Identity and Container Apps secrets.

## Actions before release 1.0

1. **Account deletion (V8):** an endpoint and a web page that delete the user's data in every module and their blobs.
2. **A rate limit for the whole API (V11):** per user, generous (sync bursts), or at the ingress.
3. **Session storage in the web app (V3):** decide `localStorage` or `sessionStorage` before the app is public.
4. **Secret scanning (V10):** gitleaks before each release, or GitHub Advanced Security if the repository becomes public.
5. **A threat model document (V1):** one page of data flows and STRIDE per trust boundary.
