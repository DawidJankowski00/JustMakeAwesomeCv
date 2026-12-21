# JustMakeAwesomeCv web app — user guide

The web app builds CVs and keeps your job search in one place: job offers with their recruitment stages and files, the profile library your CVs are built from, and statistics. In the local edition, the web app is served directly by your [desktop app](../desktop/user-guide.md) at `http://127.0.0.1:47820` (no cloud account required). It works in any modern browser, in English or Polish, and everything except the optional AI features works offline.

## Main menu

The same menu is at the top of every page, also in the CV creator: **Home**, **CV creator**, **My CVs**, **Offers**, **My skills**, **Statistics** and **Settings**. The current page is highlighted. In a narrow window the menu opens with the **Menu** button.

You can leave the CV creator through the menu at any time: changes you have not saved are kept in this browser and come back when you open the CV again. Only when the browser cannot keep them (its storage is full or blocked) does the app ask first. Without signing in you can use **Home** and **CV creator**; the other pages ask you to sign in and then open.

## Home

**Home** has two large buttons, **Saved job offers** and **CV creator**, and links to add an offer, **My CVs**, **My skills** and **Statistics**. When you are signed in, it also lists the five offers and the five CVs you changed last; click one to open it. Without signing in, **CV creator** opens at once and **Saved job offers** asks you to sign in first.

## When the app is updated

The web app is updated together with the desktop app. A page that stayed open during an update notices it when you come back to it:

- If you changed nothing on the page, it refreshes by itself.
- Otherwise a bar says **A new version is ready** and waits until you click **Refresh**. Unsaved changes of a CV are kept; about other unsaved forms the app asks first.
- While the app restarts, the bar says that it is not answering. The page connects again by itself and repeats what failed.

## Opening and signing in

1. Make sure the **JustMakeAwesomeCv desktop app** is running (it stays in the system tray when you close its window).
2. Click **Open web app** in the desktop app (**Settings → Web app and extension**) or in the Windows tray icon menu.
3. Your browser opens with a one-time sign-in link (valid for 60 seconds) and signs you in automatically. Your browser session stays active for 30 days.

If you open `http://127.0.0.1:47820` without an active session, click **Sign in through the desktop app** on the sign-in page (the editor's sign-in button does the same). Your browser asks to open JustMakeAwsomeCv; the app, started if needed, then opens the web app signed in, in your **default browser**. A page waiting in the same browser signs in by itself. If nothing happens, start the app from the Start menu and try again, or continue in guest mode.

### Guest mode (without signing in)

Choose **Continue without an account**, or **CV creator** in the main menu:

- The editor has a live A4 preview. Fill in the sections on the left; the preview updates as you type. Click a section's title to fold or open it; the editor remembers it. Empty optional sections start folded.
- Under **Style** you see the chosen template and a few others; **Show all templates** shows all 41. The colour, the font, the number of pages and page breaks are under **Colour, font and pages**.
- Guest CVs are kept in this browser's storage only, by themselves, and work offline once loaded.
- **Save** keeps the CV in your local database: as a new CV or as a new version of a saved one in the same language, optionally as the **main CV**. The editor then goes on in the saved CV. When the saved CV was changed elsewhere meanwhile, you are asked first. **Save and download PDF** does both at once. Without an active session, **Save** first says what this browser keeps by itself; from there you sign in through the desktop app and go on saving, or keep a copy in this browser.
- **More** holds the rest:
  - **Open from the app** lists your saved CVs. The CV of this browser stays in it and is back when you open the guest editor. Without an active session it signs you in through the desktop app first.
  - **Saved CVs** shows the copies kept in this browser; **Keep a copy in this browser** adds the CV as it is now.
  - **Load example** fills the form with an invented person.
  - **Export JSON** saves the CV as a CVMaker-compatible file. **Import JSON** opens one.
  - **Clear all fields** empties the form, after asking.
- **Download PDF** opens the browser's print dialog (choose **Save as PDF** as the printer).

If you created guest CVs before connecting to the desktop app, **My CVs** offers **Move to my account** to copy them into your local database.

## CVs

**My CVs** lists the CVs stored in your local database (`server/jmac.db`).

- **New CV** opens the editor. **Save** records a new version each time. Unsaved changes are kept in the browser and restored if the tab closes.
- **Versions** shows every saved version: how it was created (edited, imported or restored), a preview, a **PDF** download (rendered locally by your installed Microsoft Edge or Google Chrome), and **Restore this version** (which creates a new version so nothing is lost).
- **Undo and Redo:** the arrows in the toolbar, or `Ctrl+Z` and `Ctrl+Y` (also inside a text field), go back and forward several times. Edits you have not saved come first, with the typing in one field as one step; then the saved changes, also those made by an assistant. Point at the button to see what is next, for example **Undo: Summary (Assistant)**. Undoing a saved change adds a new version, so nothing leaves the history. When the CV was changed elsewhere in the meantime, the newest version is shown first and nothing is undone until you click again. A CV kept only in this browser has the same steps until you close the page.
- **Changes panel:** inside the CV creator, click **Changes** in the toolbar to open the right-side panel listing unsaved edits at the top and saved versions newest first (who made each version — You, Assistant or Restored — when, the note, and field-by-field differences with removed words struck through and added words underlined). Click a change to jump to its field in the form, review warnings about technologies not in **My skills**, click **Go back to this version** on any older version to restore it, or load older versions beyond the latest 20 on demand. Below 1280 px the panel folds under the **Changes** button (full-width sheet on a phone).
- **Main CVs:** pick one main CV in Polish and one in English (**Make main**). They are the default CVs of each language and can be copied into an offer's `CV` folder from the desktop app.
- If the same CV was changed in another tab or window, saving asks whether to save yours as a new version or load the latest one.

## My skills

**My skills** is your profile library, the entries your CVs are built from: skills (from a technology catalogue), certificates, education, languages, projects with their elements and positions with separate bullets. The desktop app edits the same data on its **My skills** page.

- **Overview** shows all of it at a glance: skills grouped by category with their level and years, experience, projects, certificates (those past their date are marked), education and languages, each with a count.
- **Add from a file or GitHub** (next to the page title) is the one place to fill the library from outside: your CV or LinkedIn profile as a PDF, your projects from GitHub, or a CVMaker file. A PDF gives proposals to review: while some wait, the tab **Proposals** shows their number. What was saved automatically is listed there too; the link at the bottom of **Add from a file or GitHub** always leads to it.
- **Add from GitHub:** Type a GitHub account: its public repositories are read from GitHub when you click (only `api.github.com`, without signing in; GitHub allows 60 such requests an hour). Choose a repository to fill in the project from it (name, link and the technologies the repository lists). The proposal shows where each element comes from in the repository and what was left out because the repository does not state it: technologies, numbers and anything about a person are never added. Check and correct every field; nothing is saved before you save it. A repository you already have as a project updates that project, and what you wrote yourself stays.
- **Find in everything** filters every section at once (any case, Polish letters optional) and shows the bullets it found.
- **Add a skill** (on the overview and in **Skills**): type a name or an alias ("k8s" finds Kubernetes) and press Enter, or choose from what is found; it is saved at once. A name the catalogue does not know is added with its button, after you choose a category.
- **Each section** is a list. **Edit** opens the form of one entry (or one skill: level, years, highlight); **More** next to an entry moves or deletes it. Fields you rarely need are under **More details**, which shows how many are filled in and stays open the next time once you open it. A form with changes asks before you leave it.
- **The other language.** When some texts of an entry are in one language only, the form says how many, and **Fill in the missing languages** suggests translations of your own text; nothing is saved before you save the form.

To get started quickly, **Import from CVMaker** (in **Add from a file or GitHub**) reads a CVMaker JSON file (or one exported from the editor) and adds its positions, projects, skills, certificates, education and languages to the library; personal details and the photo are not imported. **Replace the current library** clears the library first without affecting existing CVs.

## Offers

**Offers** shows your job offers as a **Table** or a **Board** (columns by recruitment stage).

- **Add an offer:** click **New offer** (or press `Ctrl+N`), paste a job link anywhere on the page (`Ctrl+V`), or save directly from job portals using the [browser extension](../extension/user-guide.md). The link, the position and the company are enough (the link is optional): click **Save offer** or press `Enter`. The other fields, the stage and the CV are under **More details**, which says how many of them are filled in and stays open or folded as you left it. While you type, the app warns if the offer or a similar position at the same company is already saved.
- **Fill in from the offer text:** open it, paste the posting text and click **Fill in**: AI reads the title, company, location, salary and skills into empty fields. **More details** opens to show what was filled in. Review before saving.
- **Search** is always above the list (it is insensitive to Polish diacritics). **Filters** opens the stage, the portal, the work mode and the order: last change, application date, company, position or stage. The button says how many filters are on, and **Clear filters** removes them.
- **Change the stage** from the table, by dragging a card on the board, or on the offer's page. There a stage chosen with the mouse is saved at once; on the keyboard, or after **Add a note**, click **Change stage**. On the board, you can also use the keyboard: focus a card's handle, press `Space`, move with arrow keys, and press `Space` again.
- **CV for this offer:** choose one of your saved CVs when you add an offer or later on the offer's page (the CVs made for the offer come first). The offer remembers the version you chose, also when the CV changes later, and its PDF is added to the offer's `CV` folder (rendered locally by your installed Microsoft Edge or Google Chrome). If the PDF cannot be made, the choice stays and **Add the PDF to the CV folder** tries again. Removing the choice keeps the files.
- **The offer's page** starts with the **Next step**: the stage, the next reminder (reminders are made in the desktop app; **Mark as done** shows the one after it) and the chosen CV. Below are the details to read. **Edit** opens the fields, and the app asks before unsaved changes are lost. **Delete offer** is under **More**.
- **Timeline** (the stage changes) and **Files** start folded. Click one to open it; it then stays open on every offer.
- **Files:** choose a folder and click **Add files**, or drop files on a folder (PDF, DOCX, ZIP, PNG, JPG, TXT, MD and EML, up to 25 MB each). Preview, download or delete them. **New folder** is under **More** next to it. Files sync with the offer's folder in the desktop app.

## Settings (AI — Gemini API key)

Open **Settings** in the navigation bar to configure your own free-tier Gemini API key (from [Google AI Studio](https://aistudio.google.com/apikey)):

- Paste your key into **Gemini API key**, click **Save key**, and click **Test** to verify it works.
- Click **Remove** to delete the key.
- The page also displays your configured daily AI request limit.

The key is shared with the desktop app, stored encrypted on your computer (DPAPI on Windows / Keychain on macOS), and never displayed again after saving. Without a key, all non-AI features continue to work normally.

## Statistics

**Statistics** shows your recruitment funnel (how many applications reached each stage), offers by current stage, response rate, and average time spent in each stage.

## Your data and privacy

- **Everything stays on this computer.** The local server listens only on `127.0.0.1` (unreachable from the network), uses bearer tokens (no cookies) and blocks requests from other websites.
- Offer text and uploaded files are treated strictly as untrusted data — never executed or rendered as HTML.
- Only the text you explicitly submit to an AI action (such as reading an offer's text) is sent to Google Gemini using your own API key.
- **Sign out** clears this browser's session token. To revoke all browser and extension sessions at once, use **Sign out everywhere** in the desktop app (**Settings → Web app and extension → Advanced**).
- Guest CVs remain in this browser's local storage until you move them or clear site data.

## Keyboard

| Keys                | Where       | Action                        |
| ------------------- | ----------- | ----------------------------- |
| `Ctrl+Z`            | CV creator  | Undo                          |
| `Ctrl+Y`            | CV creator  | Redo                          |
| `Ctrl+N`            | Offers      | New offer                     |
| `Ctrl+V`            | Offers      | Add an offer from a job link  |
| `Space`, arrow keys | Offer board | Pick up, move and drop a card |
| `Escape`            | Offer board | Cancel moving a card          |
