# JustMakeAwsomeCv desktop app — user guide

The desktop app keeps your job offers and recruitment stages on your computer and in the cloud. It works offline, keeps a folder on disk for every offer (CV, recruitment tasks, correspondence, notes) and syncs everything with the web app. It runs on Windows 10 (version 2004 or later) and 11, and on macOS 13 or later.

## Install

Download the installer from the releases page of the desktop app (the **Desktop x.y.z** release).

### Windows

1. Run `JustMakeAwsomeCv-win-Setup.exe`. It installs the app for your user only, so it needs no administrator rights. The app goes to `%LocalAppData%\JustMakeAwsomeCv`, with shortcuts on the desktop and in the Start menu, and starts when the installation ends.
2. The installer is not code-signed yet, so Windows SmartScreen may say "Windows protected your PC". Choose **More info**, then **Run anyway**.

If you do not want to install anything, `JustMakeAwsomeCv-win-Portable.zip` holds the same app. Unpack it anywhere and run `JustMakeAwsomeCv.exe`. The portable copy updates itself in place.

### macOS

1. Open `JustMakeAwsomeCv-osx-Setup.pkg` and follow the installer. You can install for yourself (`~/Applications`) or for all users (`/Applications`).
2. The app is not signed with an Apple Developer ID yet, so macOS blocks it the first time. Open **System Settings → Privacy & Security**, find the message about JustMakeAwsomeCv and choose **Open Anyway**. You need to do this once.

`JustMakeAwsomeCv-osx-Portable.zip` holds the app bundle without an installer.

## First start

1. **Sign in** with your Microsoft, Google or e-mail account. This is the same account as in the web app. The sign-in opens in your browser and comes back to the app. You stay signed in on this computer until you sign out.
2. The app downloads your offers and stages. Your offers are kept on the computer, so you can read them and work on them offline too.
3. The **working folder** (by default `Documents/JustMakeAwsomeCv`) gets one folder for every offer. You can change it in **Settings**.

## Offers

- **List and board.** The offers page shows a table with search, filters (stage, work mode, offers in progress, offers to follow up) and sorting. The **Board** switch shows one column per stage. To move an offer to another stage, drag its card or use the card's arrow buttons.
- **Details.** Select an offer to see its details, the history of its stages and its files.
- **New offer** (Ctrl+N / Cmd+N). While you type, the app warns about an offer you already have with the same company, title or link. Under **Fill in from the offer's text**, paste the offer and choose **Fill in**: the AI fills in the empty fields and leaves what you typed (see [AI](#ai)).
- **Reminders.** In an offer's details, add a reminder for a day (what to do, e.g. "call back"); it comes at 9:00 that day as a system notification on Windows, and clicking it opens the offer. **Done** marks it done (it stays, crossed out). Reminders reach your account with the sync, also when added offline, and Claude can add them too.
- **Follow-up reminders.** An offer still waiting for an answer (applied or in progress) that has not changed for 7 days is marked "to follow up". You can change the number of days in **Settings**. **Remind me in a week** in the details puts the reminder off. On Windows a system notification tells you when an offer starts waiting (one notice for several offers, and again a week later while one still waits); clicking it opens the offer. Turn it off in **Settings**. macOS has no notifications yet: the offers stay marked in the list.
- **Match.** **Check match** compares the offer with your profile and main CV, using the server's AI. **Tailor CV in the web app** opens the tailoring page for that offer.

## Offline work and sync

Everything you change is saved on your computer at once and sent to the server in the background, every two minutes and as soon as the network comes back. If the same offer changed in two places, the later stage change wins and both stages stay in the history.

## Offer folders and files

Each offer has a folder in the working folder, with the subfolders of your folder template (by default `CV`, `Recruitment tasks`, `Correspondence`, `Notes` and `Other`). You can add your own subfolders as well. Files you put there are uploaded to the cloud, and files added in the web app or on another computer are downloaded. If one file changed both here and elsewhere, the app keeps both copies. The copy from this computer gets its name and the date. A deleted file goes to the recycle bin (Windows) or the bin (macOS). A folder marked **Only on this computer** is never uploaded.

## Main CVs

**Main CVs** shows your main CV for each language (Polish and English) and its versions. You can open any version as a PDF, choose which CV is the main one, and add the main CV to an offer's `CV` folder.

## Import from Offers_administrator

**Import** reads the folders of the previous Offers_administrator app: offer folders with `info.txt`, their files and CVMaker CVs, and the old main CVs. Nothing in the old folders changes. If you run the import again, it adds only what is missing.

## AI

**Fill in** in a new offer reads the offer's fields from its text. **Settings → Where the AI runs** decides who reads it:

- **On the server** (default): the server's AI reads it, which counts against your daily AI limit.
- **Claude Code on this computer**: your own [Claude Code](https://claude.com/claude-code) reads it, using your Claude account, so it does not count against the daily limit. Install Claude Code, run `claude` once and sign in. Then choose **Test Claude Code** in Settings. Claude Code runs without any tools, in an empty temporary folder, and the server checks its answer by the same rules as its own. The offer's text goes to Anthropic under the terms of your Claude account.

## Claude (MCP server)

The app comes with a local MCP server, so [Claude Code](https://claude.com/claude-code) and Claude Desktop can work with your data: your offers, their stages, notes and files on this computer, and, while you are signed in to this app, your profile and CVs. Nothing leaves this computer except what Claude reads in a conversation.

Connect it in **Settings → Claude (MCP server)**:

- **Copy the command for Claude Code** copies `claude mcp add --scope user jmac -- "<the server's path>"`. Run it once in a terminal; Claude Code then has the server in every folder.
- **Add to Claude Desktop** prepares an extension (`jmac.mcpb`) and opens it: confirm the installation in Claude Desktop. Claude Desktop keeps its own copy of the server, so after an update of this app add it again.

What Claude can do:

- **Read**: search offers, read an offer and its files (PDF, DOCX and text files), check whether a posting is already saved, recruitment statistics, your profile and your CVs. Folders kept only on this computer are never shown. The contact data and the photo of your CVs are left out.
- **Change** (only after you tick **Let Claude make changes**; off by default): save a new offer, change an offer's stage, add a note after an offer's notes, add a reminder to an offer, save a text file in an offer's folder. Nothing is ever deleted or overwritten; at most 5 changes a minute and 20 a session. Changes reach your account at the next sync: the server syncs by itself while you are signed in to this app, also with the app closed.
- **Ready-made scenarios** (prompts in Claude): prepare for an interview, follow up on applications, write a cover letter, analyse an offer, the weekly summary. They ask Claude to use only facts from your profile.

**What Claude did recently** in the same settings lists every call (without the content of offers, notes or files).

The server is installed in the `mcp` folder of the data folder, outside the app's own folder, so an update of the app never stops a conversation. A server Claude is running is replaced the next time Claude starts it.

## Tray icon (Windows)

While the app runs, its icon sits in the notification area of the taskbar. A click brings the window back. Its menu (right click):

- **New offer from the clipboard**: copy a posting's link, or its whole text, and choose this. A link goes into the offer's link (the app looks for duplicates at once); any other text goes into the offer's text, which **Fill in** reads the fields from.
- **Quit** closes the app.

## Keyboard shortcuts

On macOS, use Cmd instead of Ctrl.

| Shortcut | Action                                                                             |
| -------- | ---------------------------------------------------------------------------------- |
| Ctrl+N   | New offer                                                                          |
| Ctrl+F   | Search the offers                                                                  |
| F5       | Refresh                                                                            |
| Ctrl+K   | Command palette: actions, jump to an offer, move the selected offer to a stage     |

## Updates

The installed app checks for a new version each time it starts and downloads it in the background. Usually it downloads only the changes. When the download ends, a banner on the offers page says **Version x.y.z is ready**:

- the update is installed the next time you start the app, or
- **Restart now** installs it at once and starts the new version.

**Settings → Updates** shows your version and has **Check now**. To stop the automatic check, clear **Check for updates when the app starts** and choose **Save**. A build without an update address (or one run from the source code) says so there, and you then download new versions from the releases page yourself.

## Settings

- **Theme** and **Language** (English or Polish). A language change applies after a restart.
- **Server address** and **Web app address**: where your data lives. You only need to change them for your own server. They apply after a restart.
- **Working folder**: where the offer folders are kept.
- **Where the AI runs** and the Claude Code program.
- **Check for updates when the app starts**.
- **Remind me with a system notification** when an application waits for a follow-up (Windows).
- **Claude (MCP server)**: connecting Claude Code and Claude Desktop, the permission for changes and the call log (see [Claude](#claude-mcp-server)).

## Your data on this computer

| What                                                                  | Where                                                                                     |
| --------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| Offer folders and files                                                | the working folder (Settings)                                                              |
| Local database (offers, changes waiting to be sent, settings) and logs | Windows: `%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data`; macOS: the app's folder in `~/Library` |
| The app itself                                                         | Windows: `%LocalAppData%\JustMakeAwsomeCv`; macOS: where you installed it                    |

The sign-in is kept encrypted (Windows: DPAPI, macOS: the keychain). When something goes wrong, the logs are in the `logs` folder of the data folder, one file a day, kept for 7 days. Log entries contain no file contents and no storage links.

## Uninstall

- **Windows:** **Settings → Apps → Installed apps → JustMakeAwsomeCv → Uninstall**. This removes the app and its shortcuts.
- **macOS:** move the app to the Bin.

Uninstalling leaves your working folder and your local data in place. Delete the data folder listed above if you want to remove them too. Your data in the cloud stays in your account.

## Troubleshooting

- **"Server unavailable".** The server may be waking up after a quiet period, which takes up to a minute. The app retries on its own, and you can keep working offline meanwhile.
- **"Your session has ended".** Sign in again. Changes you made are kept and sent after you sign in.
- **The update did not work.** Check the connection and choose **Check now** in Settings, or download the new version from the releases page.
- **Claude Code is not found or not signed in.** Run `claude` in a terminal once and sign in, or enter the program's full path in Settings.
