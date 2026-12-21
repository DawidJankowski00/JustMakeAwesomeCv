# Browser extension

Saves the job offer the user has open on JustJoinIT, theprotocol.it, OLX, praca.pl or LinkedIn. Built with WXT (Manifest V3), React and Tailwind CSS.

- **Content script** (only on the five portals): shows the "Save to JustMakeAwsomeCv" button on offer pages (also after SPA navigation) and whether the offer is already saved. The offer is read from the page only when the user clicks the button, presses Alt+Shift+S or uses the context menu.
- **Service worker**: the only part that calls the API: sign-in, duplicate check (cached for 10 minutes), saving with an `Idempotency-Key`, and an offline queue retried with `chrome.alarms` (the badge shows the number of waiting offers).
- **New version** (local edition): every 15 minutes the service worker asks `GET /api/v1/local/extension` which version the desktop app installed. When it is newer and the files on the disk match, the extension reloads itself, once for a version and only while nothing is being saved and no page of the extension is open. A version that asks for more access waits for the user in the popup.
- **Side panel**: the form with the fields read from the page, to check and correct before saving.
- **Popup**: account, waiting offers, recently saved offers. **Options**: language, stage and CV language of saved offers.

Signing out removes everything the extension keeps for the user (waiting offers, recently saved offers, drafts, cached checks and the account). When another account signs in after a session expired, it starts clean, so offers are never sent under the wrong account.

Permissions: `storage`, `sidePanel`, `contextMenus`, `alarms`; hosts: `http://127.0.0.1/*` (local edition) or the configured API origin. On LinkedIn the extension reads only the job that is open, after the user asks, and sends nothing to LinkedIn.

## Build configuration

Set as environment variables when building (`pnpm --filter @jmac/extension build:local` for the local edition, or `pnpm --filter @jmac/extension build` for development):

| Variable | Default | Meaning |
|---|---|---|
| `JMAC_AUTH` | `development` | `local`: local edition pairing (`--mode local-edition`); `development`: development sign-in of a local API |
| `JMAC_VERSION` | `version` of `package.json` | Version in the manifest (the release build passes the app's version) |
| `JMAC_API_URL` | `http://127.0.0.1:47820` (`local`) / `http://localhost:5180` | API origin |
| `JMAC_WEB_URL` | `http://127.0.0.1:47820` (`local`) / `http://localhost:5173` | Web app origin (links to saved offers) |

Unpacked builds carry a fixed ID (`jcjjajnknigjogdgigefgijfmhfccgha`). Load `.output/chrome-mv3` with "Load unpacked" on `chrome://extensions`.

## Tests

| Task | Command |
|---|---|
| Unit and integration tests (fake browser APIs, API faked with MSW) | `pnpm --filter @jmac/extension test` |
| E2E with the extension loaded in Chromium (portal pages from fixtures, local mock API) | `pnpm --filter @jmac/extension test:e2e` |

The E2E tests need Playwright's Chromium (`pnpm --filter @jmac/extension exec playwright install chromium`); branded Chrome does not load unpacked extensions from the command line. Where it cannot start, they run in the installed Edge and say so. `CHROMIUM_PATH` points them at another Chromium build.

`assets/icon.svg` is the source of the toolbar icons in `public/icon/`.
