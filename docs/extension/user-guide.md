# JustMakeAwsomeCv browser extension — user guide

The extension saves the job offer you have open to your JustMakeAwsomeCv account, with one click. It works in Chrome
(and other Chromium browsers) on JustJoinIT, theprotocol.it, OLX, praca.pl and LinkedIn.

## Install and connect (local edition)

The desktop app ships the unpacked browser extension and keeps it up to date in `<data folder>\extension` (on Windows:
`%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data\extension`). Because the extension is installed in Chrome's developer mode
directly from that folder, it never needs a Chrome Web Store account and stays in sync when the desktop app updates.

1. In the desktop app, open **Settings → Web app and browser extension** and click **Install the extension**.
2. Open `chrome://extensions` in Chrome (or `edge://extensions` in Edge) — you can use **Copy chrome://extensions** in Settings.
3. Turn on **Developer mode** in the top-right corner.
4. Click **Load unpacked** and select the `<data folder>\extension` folder shown in Settings (use **Copy folder path** to paste it directly). Pin the extension to the toolbar.
5. In the desktop app Settings, click **Connect the browser extension** to generate an 8-character pairing code (valid for 5 minutes).
6. Open the extension popup, enter the code (and port if you changed it from `47820`), and connect. Click **Check connection** in Settings to verify that the extension is paired.

After a desktop app update, the files in `<data folder>\extension` are updated automatically; click the reload icon on the
extension card in `chrome://extensions` if Chrome is already open.

## Save an offer

On an offer page the extension shows **Save to JustMakeAwsomeCv**. You can also press **Alt+Shift+S** or use **Save job
offer to JustMakeAwsomeCv** in the right-click menu.

1. The side panel opens with the fields read from the page: job title, company, location, work mode, salary (from, to,
   currency, period, gross or net), technologies, description and the application link.
2. Check and correct them. Choose the **Stage** (by default **Saved**) and, if you like, the **CV language** and a note.
3. **Save.** The offer appears at once in the web app and, after its next sync, in the desktop app.

If the offer is already in your account, the button says so (**✓ Saved**, with its stage and date) and opens it in
JustMakeAwsomeCv instead.

## Offline

If the server cannot be reached, the offer waits in the browser and is sent by itself later. The toolbar icon shows how
many offers are waiting; the popup lists them, with **Send now** and, for one the server refused, **Discard**.

## Popup and settings

The popup shows your account, offers waiting to be sent, and the offers recently saved from this browser.
**Settings** sets the extension's language (English or Polish) and the default stage and CV language of saved offers.

## Privacy

- The extension reads a page only when you click the button, press the shortcut or use the menu. It never reads pages in
  the background.
- On LinkedIn it reads only the job you have open. It sends nothing to LinkedIn, never opens other pages there and does
  not collect anyone's personal data.
- It talks only to the JustMakeAwsomeCv API (and to the sign-in service).
- **Sign out** removes everything the extension keeps: offers waiting to be sent, recently saved offers, drafts and the
  account.

## Troubleshooting

- **No button on an offer page:** reload the page. The button appears only on offer pages of the five portals.
- **"Open the JustMakeAwsomeCv side panel from the browser toolbar":** the browser blocked opening the panel; open it
  from the extension's icon.
- **"Your session has ended":** sign in again in the popup, then save again.
