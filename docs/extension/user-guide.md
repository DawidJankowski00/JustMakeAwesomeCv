# JustMakeAwesomeCv browser extension — user guide

The extension saves the job offer you have open directly to your local [JustMakeAwesomeCv desktop app](../desktop/user-guide.md), with one click. It works in Chrome, Microsoft Edge and other Chromium browsers on JustJoinIT, theprotocol.it, OLX, praca.pl and LinkedIn.

## Install and connect

The desktop app ships the unpacked browser extension and keeps it up to date in `<data folder>\extension` (on Windows: `%UserProfile%\JustMakeAwsomeCv\extension`). Because Chrome loads it directly from that folder in developer mode, it needs no Chrome Web Store account and updates alongside the desktop app.

1. Make sure the desktop app is running, then open **Settings → Web app and extension** and click **Install the extension**.
2. Open `chrome://extensions` in Chrome (or `edge://extensions` in Edge) — you can click **Copy chrome://extensions** in Settings.
3. Turn on **Developer mode** in the top-right corner.
4. Click **Load unpacked** and select the `<data folder>\extension` folder shown in Settings (use **Copy folder path** to paste it directly). Pin the extension to the toolbar.
5. In the same section of the desktop app, click **Connect the browser extension** to generate an 8-character pairing code (valid for 5 minutes).
6. Open the extension popup, enter the pairing code (and the **Local API port** if you changed it from `47820`), and click **Connect**. Click **Check connection** in the desktop app to confirm it is paired.

## Updates

After a desktop app update, the files in `<data folder>\extension` are replaced automatically and an open browser switches to the new extension by itself, usually within 15 minutes. It waits while an offer is being saved or the popup, side panel or settings are open. The pairing, the settings and the offers waiting to be sent stay.

- **Offer pages that were already open** show **Refresh the page**: refresh them before you save an offer.
- **A version that needs more access** (for example to another job portal) is not switched on by itself: the popup says what it needs, and you choose **Use the new version**.
- **Once by hand:** extensions installed before this feature cannot do it yet. After that app update, click the reload icon on the extension card in `chrome://extensions` or restart the browser.

## Save an offer

On an offer page on any of the five supported portals, the extension shows **Save to JustMakeAwsomeCv**. You can also press **Alt+Shift+S** or choose **Save job offer to JustMakeAwsomeCv** from the right-click menu.

1. The side panel opens with the fields read from the page: job title, company, location, work mode, salary (from, to, currency, period, gross or net), technologies, description and application link.
2. Check and edit them if needed. Choose the **Stage** (default: **Saved**) and, optionally, the **CV language** and a note.
3. Click **Save.** The offer appears immediately in the [web app](../web/user-guide.md) and, on the next sync, in the desktop app.

If the offer is already saved, the button displays **✓ Saved** (with its stage and date) and opens it in the web app instead.

## When the desktop app is closed (offline queue)

If the desktop app is not running (so the local server cannot be reached), the offer waits safely in the browser and is sent automatically once the desktop app starts again. The toolbar icon shows how many offers are waiting; the popup lists them with **Send now** and, for an entry the server refused, **Discard**.

## Popup and settings

The popup shows your connection status, offers waiting to be sent, and offers recently saved from this browser. **Settings** lets you choose the extension's language (English or Polish), the default stage and the default CV language for saved offers.

## Privacy

- The extension reads a page only when you click the button, press the shortcut or use the right-click menu. It never reads pages in the background.
- On LinkedIn it reads only the job posting you currently have open. It sends no requests to LinkedIn, never opens other pages and collects no third-party personal data.
- It communicates only with your local JustMakeAwesomeCv API on `127.0.0.1` (default port `47820`). Nothing is sent to any external server.
- **Disconnect** in the popup removes the pairing token and clears the extension's stored state (queued offers, recent offers and drafts). You can also revoke the extension from the desktop app under **Settings → Web app and extension → Advanced → Connected browsers and extensions**.

## Troubleshooting

- **No button on an offer page:** reload the page. The button appears only on individual offer pages of the five supported portals.
- **"Open the JustMakeAwsomeCv side panel from the browser toolbar":** the browser blocked opening the panel automatically; click the extension's toolbar icon to open it.
- **The extension still has the old version:** it tries each new version once. Click the reload icon on its card in `chrome://extensions` (or `edge://extensions`), and check that it was loaded from the folder shown in the desktop app's **Settings**.
- **Cannot reach the local server:** make sure the desktop app is running (check the system tray on Windows) and that **Local API port** in the extension matches **Settings → Web app and extension → Advanced → Local server port** in the desktop app (default `47820`).
- **The connection ended (expired or revoked):** generate a new 8-character pairing code in the desktop app (**Settings → Web app and extension → Connect the browser extension**) and enter it in the extension popup.
