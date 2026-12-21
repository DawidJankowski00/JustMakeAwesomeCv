# JustMakeAwesomeCv desktop app — user guide

The desktop app is the all-in-one home for your job search. Everything stays on your computer — no cloud account, no external database and no subscription. When you start the desktop app, it starts a local server in the background (`http://127.0.0.1:47820`) that also serves the [web app](../web/user-guide.md), connects to the [browser extension](../extension/user-guide.md) and syncs with the local MCP server for Claude. Everything except the optional AI features works completely offline.

The local edition currently runs on **Windows 10 (version 2004 or later) and 11**. macOS packaging for the local edition is not available yet.

## Install

Download the Windows installer from the [releases page](https://github.com/DawidJankowski00/JustMakeAwesomeCv/releases/latest) (or build it locally — see [desktop releases](../setup/desktop-release.md)).

### Windows

1. Run `JustMakeAwsomeCv-win-Setup.exe`. It installs for your user only, so it needs no administrator rights. The app goes to `%LocalAppData%\JustMakeAwsomeCv`, with shortcuts on the desktop and in the Start menu, and starts when installation finishes.
2. The installer is not code-signed yet, so Windows SmartScreen may say "Windows protected your PC". Choose **More info**, then **Run anyway**.

If you prefer not to install, `JustMakeAwsomeCv-win-Portable.zip` contains the same app. Unpack it anywhere and run `JustMakeAwsomeCv.exe`.

## First start

1. The desktop app starts its local server automatically in the background (you briefly see **Starting JustMakeAwsomeCv…**).
2. On the **Welcome** page, enter **Your name**, an optional **E-mail for the CVs**, choose your **Language** (English or Polish) and click **Start**. No cloud sign-in or password is needed.
3. The app creates your **working folder** (by default `Documents/JustMakeAwsomeCv`), where each job offer gets its own folder. You can change the working folder later in **Settings → General**.

## Web app and browser extension

The local server serves the full web app (CV editor with 41 templates, profile library, offers and statistics) directly in your browser:

- Choose **Open web app** in **Settings → Web app and extension** or from the tray icon menu. Your browser opens and signs you in automatically using a one-time link. See the [web app user guide](../web/user-guide.md).
- To save job offers directly from JustJoinIT, theprotocol.it, OLX, praca.pl and LinkedIn, open **Settings → Web app and extension**, click **Install the extension** for step-by-step setup, then click **Connect the browser extension** to generate an 8-character pairing code (valid for 5 minutes). See the [browser extension user guide](../extension/user-guide.md).
- **Connected browsers and extensions** under **Advanced** in the same section lists every browser and extension paired with your local server. You can **Disconnect** a single entry or choose **Sign out everywhere** to revoke all browser and extension tokens at once.

## Offers

- **List and board.** The offers page shows a table with search (including Polish letters) and sorting. **Filters and view** opens the filters (stage, work mode, offers in progress, offers to follow up), **Refresh** and **Board**: one column per stage, where you drag cards or use the arrow buttons to move offers. When filters are on, the page says which ones, also with the panel closed; **Clear filters** turns them all off.
- **Details.** Select an offer to see its details. The title, the company, the stage and the next reminder are always in view; the rest is in four tabs, and the tab you chose stays when you select another offer:
  - **Overview:** location, work mode, salary and dates, **Open the posting**, **Copy the link** and the description.
  - **CV:** the CV for this offer, a draft to review, the match, and **Add main CV**, which copies your main CV in the offer's language into the offer's `CV` folder (the command palette, Ctrl+K, adds the one in the other language).
  - **Files:** the offer's folders and files, and **Open folder**.
  - **Notes and history:** your notes and the stages the offer went through (the history needs a connection to the local server).
- **New offer** (Ctrl+N / Cmd+N). While you type, the app warns about an existing offer with the same company, title or link. Under **Fill in from the offer's text**, paste the posting and choose **Fill in**: AI fills in the empty fields and leaves what you typed (see [AI](#ai)).
- **CV for this offer.** Choose one of your saved CVs in the new offer form or in an offer's **CV** tab (the CVs made for the offer come first). The offer remembers the version you chose and its PDF is added to the offer's `CV` folder. Offline, the choice waits on this computer and is sent by the next sync. If the PDF cannot be made, the choice stays; choose the CV again later. Removing the choice keeps the files.
- **Reminders.** In an offer's details, choose **Reminders** and add one for a date (e.g. "call back"); it arrives at 9:00 that day as a Windows notification, and clicking it opens the offer. **Done** marks it completed. What you typed and did not add waits for you with that offer until you close the app. Claude can add reminders too.
- **Follow-up reminders.** An offer still waiting for a reply (applied or in progress) with no changes for 7 days is marked "to follow up" (configurable in **Settings**). **Remind me in a week** postpones the reminder. On Windows, a system notification alerts you (turn off in **Settings → General**).
- **Match.** **Check match** in the **CV** tab compares the offer's requirements with your profile and main CV and shows what matches and what is missing.

## Local sync and offline work

The desktop app keeps its own local SQLite copy and outbox so every edit is saved immediately and synced with the local API in the background. If the same offer changed in both the web app and the desktop app, the later stage change wins and both stages stay in the history.

## Offer folders and files

Each offer has a folder in the working folder with the subfolders of your template (by default `CV`, `Recruitment tasks`, `Correspondence`, `Notes` and `Other`), plus any custom subfolders you add. Files you place there are synced with the local API so they are also visible in the web app, and files added in the web app appear in the offer's folder. If a file changed in both places, both copies are kept. Deleted files go to the recycle bin (Windows) or Bin (macOS). A subfolder marked **Only on this computer** stays in the working folder and is never synced or shown to Claude.

## My skills

**My skills** is your profile library, the entries your CVs are built from: skills, experience, projects, certificates, education and languages. The page edits the same profile library as the web app, through the local server (nothing of it is kept in the desktop app's own copy).

- **Skills.** Type a name or an alias ("k8s" finds Kubernetes) and press Enter, or click the match; a name the catalogue does not know is added with its category. **Edit** opens the fields of one skill: level, years and highlight, with the year it was last used and a note under **More details**. Every change is saved at once; one that could not be saved stays on the page with **Save skills** and **Discard changes**.
- **The other sections** are saved one entry at a time: **Add**, **Edit**, and under **More** moving and deleting. Fields you rarely need are under **More details**, which shows how many are filled in and stays open the next time once you open it. A form with changes asks before you leave it. Positions have bullets and projects have elements, in Polish, English or both. A certificate past its date is marked as expired.
- **Add from a file or GitHub** (next to the page title) is the one place to fill the library from outside: a PDF or your projects from GitHub. While proposals wait for you, the tab **Proposals** shows their number; the button at the bottom of **Add from a file or GitHub** always leads to them and to what was saved automatically.
- **Add from GitHub:** Type a GitHub account: its public repositories are read from GitHub when you click (only `api.github.com`, without signing in; GitHub allows 60 such requests an hour). Choose a repository to fill in the project from it (name, link and the technologies the repository lists). The proposal shows where each element comes from in the repository and what was left out because the repository does not state it: technologies, numbers and anything about a person are never added. Check and correct every field; nothing is saved before you save it. A repository you already have as a project updates that project, and what you wrote yourself stays.
- **Add from a PDF:** choose your CV or the PDF of your LinkedIn profile (LinkedIn: **More → Save to PDF**; up to 5 MB and 20 pages, with a text layer: a scanned page cannot be read). The local server reads the text on this computer and lists your positions, projects, schools, certificates, languages and skills in the language of the document. Only what is written in the file is kept: every entry must quote the text, names and dates that are not in it are dropped, and sections about other people (recommendations, "People also viewed") are ignored. Skills come only from the technology list; the others are named for you to add yourself. Everything goes to **Proposals** with its facts, to approve, merge or drop; new entries are saved at once only when you turned on automatic saving.
- **The other language.** A CV in English uses the English texts of your positions and projects, a Polish CV the Polish ones. When some texts of an entry are in one language only, its form says how many, and **Fill in the missing languages** suggests translations of your own text. **Experience** and **Projects** also show **Missing languages**: every such text of your library at once, listed for you to check, edit and choose; only the chosen ones are saved, and only into texts that are still empty. A translation is offered only when it keeps every number, date, technology and name of your text and adds none; otherwise it says what changed.
- **Changed elsewhere meanwhile** (e.g. in the web app): nothing is overwritten. The page shows both versions and you choose which one stays; an entry deleted elsewhere can be kept as a new one.

## Main CVs

**Main CVs** shows your main CV for Polish and English and their versions. You can open any version as a PDF (rendered locally by your installed Microsoft Edge or Google Chrome), choose which CV is the main one, and copy the main CV into an offer's `CV` folder.

## Import from Offers_administrator

**Import** reads folders from the previous Offers_administrator app: offer folders with `info.txt`, their files and CVMaker CVs, and the old main CVs. Nothing in the old folders is modified, and running the import again adds only what is missing.

## AI

AI features are optional — without AI configured, every other feature in the desktop app, web app, extension and MCP server works normally.

### Gemini API key (used for reading offers, the match, GitHub projects, translations of your profile texts and reading CV PDFs)

1. Get a free-tier API key from [Google AI Studio](https://aistudio.google.com/apikey).
2. In the desktop app, open **Settings → AI** (or **Settings** in the web app).
3. Paste the key into **Gemini API key**, click **Save key**, then click **Test** to verify it works.
4. Click **Remove** at any time to delete the stored key.

The key is stored encrypted on your computer (Windows DPAPI or macOS Keychain), is never logged and is never shown again after saving. Only the offer text or profile data needed for an AI action you trigger is sent to Google Gemini.

**AI models.** Under **Advanced** in **Settings → AI**, **AI models** shows the model of each AI feature (reading offers, the match, GitHub projects, translations, reading CV PDFs). Each one uses the recommended **Default** model. You can choose another model from the list Gemini gives for your key (**Refresh the list** reads it again); the choice is saved at once and kept in `server/ai-models.json`. Choose **Default** to go back: the default follows the app's updates. Other models were not checked with the app: their answers may be slower or worse, and their free daily limits differ.

### Claude Code on this computer (optional, for offer extraction, GitHub projects, translations and CV PDFs)

In **Settings → AI → Where the AI runs**, you can choose **Claude Code on this computer** for **Fill in** on new offers, for GitHub projects, for translations of your profile texts and for reading CV PDFs instead of your Gemini key. Install [Claude Code](https://claude.com/claude-code), run `claude` once to sign in, then click **Test Claude Code**, shown after you choose it. On Windows the app also finds the copy of Claude Code that comes with Claude Desktop (the newest one in `%LocalAppData%\Claude-Data`); that copy is not signed in on its own: the test names the program to run once in a terminal to sign in. Claude Code runs without tools in an empty temporary folder, and the local server validates its answer by the same rules.

## Claude (MCP server)

The desktop app ships a local MCP server so [Claude Code](https://claude.com/claude-code) and Claude Desktop can work with your offers, stages, notes, offer files, profile and CVs. It syncs directly with your local server using the local computer key — no cloud sign-in is required.

Connect it in **Settings → Claude**:

- **Copy the command for Claude Code** copies `claude mcp add --scope user jmac -- "<the server's path>"`. Run it once in a terminal; Claude Code then has the server in every folder.
- **Add to Claude Desktop** prepares an extension (`jmac.mcpb`) and opens it: confirm the installation in Claude Desktop. The extension starts the server installed by the app, so app updates reach Claude Desktop the next time it starts the server; you do not add the extension again. An extension added with an older version of the app carries its own server and does not update: add it once more. If the installed server is missing, the extension uses the copy it came with; open the desktop app to install it again.

What Claude can do:

- **Read:** search offers, read an offer (with the name of its CV) and its files (PDF, DOCX and text files), check duplicates, read recruitment statistics, your profile and your CVs. Folders marked **Only on this computer** are never exposed, and CV contact details and photos are left out.
  - Your profile: **get_profile** (everything or chosen sections), or one whole section of **My skills**: **get_skills**, **get_experiences**, **get_projects**, **get_certifications**, **get_educations**, **get_languages**. The address of a project that is not public is left out.
  - Your CVs: **get_main_cv** (the main CV in Polish or English), **list_cvs** and **get_cv** (any CV).
- **Change** (only after you tick **Let Claude make changes**; off by default): save a new offer, change a stage, append a note, add a reminder, save a new text file in an offer folder, propose profile skills and projects from your public GitHub repositories, or propose profile entries from a CV or LinkedIn text (pasted in the chat or a PDF in an offer folder). No offer, note, file or CV is ever deleted or replaced; rate-limited to 5 changes per minute and 20 per session.
- **Edit your CV from the chat** (the same permission): see [Editing a CV from the chat](#editing-a-cv-from-the-chat).
- **Profile proposals:** when Claude scans your public GitHub repositories, the local server reads GitHub directly (up to 3 repositories per AI call; remaining names are returned for follow-up calls) and places verified skills and projects in **My skills → Proposals** with evidence and duplicate/similarity checks (**Approve**, **Edit**, **Merge**, **Drop**, **Approve all new**). By default every proposal waits for your approval; you can optionally enable **Automatically save new profile proposals from Claude** and enter **Your GitHub login** in **Settings → Claude** (automatic saving applies only to your configured GitHub login; duplicates, similar items and other accounts still wait for approval; auto-saved items appear under **Saved by Claude**). With **propose_profile_entries**, Claude passes the text of your CV and the entries it found in it; the local server keeps only the entries written in that text, by the same rules as **Add from a PDF**.
- **Ready-made scenarios** (prompts in Claude): prepare for an interview, follow up on applications, analyse an offer, weekly summary.
- **What Claude did recently** (**Settings → Claude → Advanced**) lists every MCP call without storing the content of offers, notes, files or CVs.

The MCP executable is installed in `<data folder>\mcp`, outside the app's version folder, so app updates do not interrupt an active Claude conversation.

The data folder is outside `AppData` on purpose: Windows gives programs started by packaged apps, such as Claude Desktop, a private copy of the files there. The server refuses to work on such a copy and says what to do.

### Editing a CV from the chat

Keep the CV open in the creator on one screen and Claude on the other: you say what to change, and the change appears in the creator by itself within about 3 seconds.

**Once, before the first change**

1. Open the desktop app and leave it running (it can stay in the tray).
2. In **Settings → Claude**, tick **Let Claude make changes**.
3. Connect Claude:
   - **Claude Code:** click **Copy the command for Claude Code**, paste it in a terminal and press Enter. Then start `claude` again; `/mcp` lists **jmac** as connected.
   - **Claude Desktop:** click **Add to Claude Desktop** and confirm the installation there. Then start a new chat.

**Changing a CV**

1. Open the CV in the CV creator. You do not have to: a CV that is not open changes too.
2. In the chat, say which CV you mean and what to change:
   - **main PL** or **main EN** is your main CV in that language;
   - any other CV is called by its name. If more than one fits, Claude asks which one.
3. Claude asks for your consent to the change, unless you allowed the tool for good. Afterwards it shows what was there before and what is there now.

Examples:

- "In the summary of main PL change *Java* to *C#*."
- "In main EN, in my job at Contoso, set the role to *Senior Developer*."
- "Add to the skills of the CV *Backend 2026*: *Kubernetes*."
- "Undo." or "Undo the last two changes of main PL." and "Redo."

**What to know**

- Only the places you name change. Every change is a new version, so nothing is lost.
- **Changes** in the creator lists each change with who made it, the words removed and the words added.
- Undo works in both places, several times: in the chat, or with the arrows in the creator's toolbar (`Ctrl+Z`, `Ctrl+Y`), also for changes Claude made. "Undo" in the chat takes back the last saved change, also your own.
- Edits you have not saved in the creator stay when Claude changes another place. When both change the same place, the creator asks which one to keep.
- A technology that is not in **My skills** is saved, with a warning in the chat and in **Changes**.
- You can dictate new contact details, but Claude never sees the current ones. The photo can only be changed in the app.
- At most 30 changes per minute and 200 per session.

If Claude says that changes are turned off, tick **Let Claude make changes** and ask again: nothing has to be restarted.

## Tray icon (Windows)

While the app runs, its icon sits in the notification area of the taskbar. Closing the main window hides the window to the tray so the local server, web app and browser extension keep working; the first time, a Windows notification says so. Only **Quit** (or signing out of Windows) ends the app. If the icon cannot be shown, closing the window ends the app.

Click the tray icon to bring the window back; starting the app again (for example from the Start menu) does the same, so only one app runs. Right-click menu:

- **Open JustMakeAwsomeCv:** shows the desktop window.
- **Open web app:** opens the web app in your browser, signed in automatically.
- **New offer from the clipboard:** copies a job link (checks duplicates immediately) or offer text (ready for **Fill in**) into a new offer.
- **Quit:** stops the local server cleanly and exits the app.

Tick **Start with Windows (minimized to the tray)** in **Settings → General** if you want the local server ready automatically when you sign in to Windows.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+N | New offer |
| Ctrl+F | Search offers |
| F5 | Refresh |
| Ctrl+K | Command palette: actions, jump to an offer, open a tab of the selected offer and use what is in it, move the offer to a stage |

## Backups and your data on this computer

Everything you own lives in your **data folder** and **working folder**, never inside the installation folder:

| What | Where |
| --- | --- |
| Offer folders and files | Your working folder (default: `Documents\JustMakeAwsomeCv`; configurable in **Settings → General**) |
| User data folder | `%UserProfile%\JustMakeAwsomeCv` |
| Installed application | `%LocalAppData%\JustMakeAwsomeCv` |

Inside the user data folder:

- `jmac-desktop.db` — desktop offline copy, outbox and settings
- `server/jmac.db` — local API SQLite database (profile, CVs, offers, stages, file metadata)
- `server/files/` — stored offer files and rendered CV PDFs
- `server/backups/` — automatic SQLite backups (`jmac-YYYYMMDD-HHmm.db`)
- `server/keys/` and `server/local-client.key` — signing key, local client secret and encrypted Gemini API key (protected by Windows DPAPI)
- `server/logs/` and `logs/` — daily log files (kept for 7 days; never contain file contents, storage links or API keys)
- `mcp/` — installed MCP server
- `extension/` — unpacked browser extension (kept up to date automatically)

### Data from version 0.3.0 and earlier

Earlier versions kept the data in `%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data`. The first start of a newer version moves it: the data is copied and checked, then the earlier folder is renamed to `Data.moved` and kept as a backup (delete it when you no longer need it). If the data cannot be moved, for example because another program still uses it, the app goes on with the earlier folder and tries again at its next start; `logs/` says why. After the move:

- **Claude:** connect it again (see [Claude](#claude-mcp-server)). Remove the earlier connection first: `claude mcp remove --scope user jmac` for Claude Code, or uninstall the extension in Claude Desktop. The server in an extension made by 0.3.0 would go on showing old data.
- **Browser extension:** load it again from the new `extension` folder and pair it again.

### Backups and restore

The local server automatically creates a **daily backup** (keeping the last 7) and a **pre-upgrade backup** before every database migration.

In **Settings → Data and backups**:

- **Open data folder** opens the folder in File Explorer (copy it to an external drive or cloud backup if you want an off-device copy).
- **Back up now** creates an immediate backup in `server/backups/`.
- **Restore selected backup** saves a safety backup of your current database first, stops the local server, restores the chosen backup and re-syncs the desktop copy.

## Updates

The installed app updates itself from the [releases page](https://github.com/DawidJankowski00/JustMakeAwesomeCv/releases). When it starts, every 6 hours while it runs and soon after the computer wakes up, it checks for a new version (it asks GitHub only for the list of releases; nothing about you is sent) and downloads it in the background, usually as a small delta package. When ready, a banner shows **Version x.y.z is ready** (and, when the window is minimized or hidden in the tray, a Windows notification that opens the app). The app never restarts by itself:

- it installs automatically on the next start, or
- **Restart now** stops the local server, installs the update and restarts the app without touching your data folder.

Manage update checks under **Settings → Updates** (**Check for updates when the app starts and while it runs**, **Check now**). With the automatic check off, nothing is checked or downloaded until you click **Check now**. Without a connection the check says the update did not work, the app keeps working as it is and tries again at the next check.

One update covers every part of the app. **Versions of all parts** (below the update status) lists them with the version each one has now:

- **Desktop app**: a downloaded version waits for **Restart now** or the next start.
- **Local server with the web app**: starts with the app in the same version. When another version still runs or the server does not answer, close the app completely (also in the tray) and open it again.
- **Browser extension**: the version in the extension folder, which the app replaces at its start. An open browser switches to it by itself, usually within 15 minutes; the browser's extensions page shows the version it runs (**Reload** there takes the new one at once). The list also says when no browser is connected yet.
- **MCP server (Claude Code and Claude Desktop)**: one server for both. When Claude still runs the earlier one, close Claude Code and Claude Desktop and open them again.

A part that is behind says what happens next or what to click; **Refresh versions** checks again and tries to replace a part that was in use.

**Version 0.4.0 and earlier** cannot update themselves (they have no update address): install the next version once by hand with its `JustMakeAwsomeCv-win-Setup.exe` from the releases page, over the installed one. Your data stays. From then on updates come by themselves.

## Settings overview

The settings have sections; under each name one line says whether it is set up (for example **Not set up: no Gemini key**). The command palette (Ctrl+K) opens a section directly: type its name.

A choice (a list or a tick) is saved as soon as you make it. A value you type (a folder, a port, an address) has its own **Save** button, shown once you change it. What happened is said next to the setting; a choice that could not be saved goes back to the previous one.

- **General:** theme, language (English or Polish; applies after a restart), working folder (where offer folders are kept), **Start with Windows (minimized to the tray)** and the notifications for follow-ups (Windows).
- **AI:** where the AI runs, the Gemini API key (save, test, remove). **Advanced:** the path of Claude Code and the model of each AI feature.
- **Web app and extension:** open the web app, install and connect the browser extension. **Advanced:** **Local server port** (default `47820`; change only if another program uses that port), connected browsers and extensions, **Sign out everywhere**.
- **Claude:** connect Claude Code or Claude Desktop, allow changes, automatic saving of proposals. **Advanced:** the path of the server and what Claude did recently.
- **Data and backups:** open the data folder, back up now and, apart, restore a backup.
- **Updates:** the current version, **Check now**, the automatic check and **Versions of all parts**.

## Uninstall

Open **Settings → Apps → Installed apps → JustMakeAwsomeCv → Uninstall** (stops the local server and removes only `%LocalAppData%\JustMakeAwsomeCv` and shortcuts).

**Uninstalling never deletes your data folder or your working folder.** Reinstalling later picks up all your offers, CVs, files and settings. Delete the data folder and working folder manually only if you want to erase all local data.

## Troubleshooting

- **"The app could not start its local server" or port `47820` is busy.** Choose **Open the log** to see the cause. If another program uses port `47820`, change **Local server port** in **Settings → Web app and extension → Advanced** (choose any free port between `1024` and `65535`) and update the port in the browser extension popup if paired.
- **PDF generation says no browser is available.** Server-side CV PDF rendering uses your installed Microsoft Edge or Google Chrome in headless mode. Install Edge or Chrome, or use **Download PDF** (browser print dialog) in the web app.
- **AI buttons say no key is configured or key is invalid.** Open **Settings → AI**, enter a valid Gemini API key from Google AI Studio and click **Save key** and **Test**.
- **Claude Code is not found or not signed in.** Install Claude Code, or enter its full path in **Settings → AI → Advanced**. When the test says it is not signed in, run the program it names once in a terminal and sign in.
- **Claude shows old offers, or says it was started by a packaged app.** Start the desktop app from the Start menu once, then connect Claude again in **Settings → Claude** (remove the earlier connection first).
- **The web app or extension cannot connect.** Make sure the desktop app is running (check the system tray icon on Windows).
