# Ease of use

What people do with the app every day, how many steps it takes, the target, and the rules every screen follows. The state
before the simplification (2026-12-16, after version 0.4.4).

## How it was measured

- **Web app:** walked through in Chrome (1440 × 900) against a local API with invented data: 7 offers, 2 CVs and the
  profile of the sample CV. Every click and every filled-in or chosen field was counted from **Home**, signed in.
- **Desktop app:** counted in the pages' code, from the **Offers** page, which opens first. Not walked through on screen
  yet, so these numbers are marked with ¹.
- A choice in a list counts as a field. Typing on the keyboard counts once for each field. The browser's own print
  window is not counted.

## Everyday tasks

| Task | Web today | Web target | Desktop today¹ | Desktop target |
|---|---|---|---|---|
| Save an offer by hand | 3 clicks, 2 fields | 2 clicks, 2 fields | 2 clicks, 2 fields | 2 clicks, 2 fields |
| Find an offer and open it | 2 clicks, 1 field | 2 clicks, 1 field | 1 click, 1 field | 1 click, 1 field |
| Change an offer's stage, from the list | 1 click, 1 field | 1 click, 1 field | 1 click, 1 field | 1 click, 1 field |
| Change an offer's stage, on its page | 3 clicks, 1 field | 2 clicks, 1 field | the same as above | the same as above |
| Open the main CV, correct it, save it and download it | 4 clicks, 1 field | 4 clicks, 1 field | in the web app | in the web app |
| Make a new CV, save it in the app and download it | 4 clicks, the CV's fields and 1 for its name | 3 clicks, the CV's fields and 1 for its name | in the web app | in the web app |
| Choose a saved CV for an offer | 3 clicks, 1 field | 2 clicks, 1 field | 2 clicks, 1 field | 2 clicks, 1 field¹ |
| Add a skill | 2 clicks, 1 field (2 for a name the app does not know: its category) | 1 click and Enter, 1 field | 3 clicks, 1 field | 2 clicks, 1 field |

The number of clicks is already low. What makes the app tiring is how much there is to look at before the right click.

## How much is on the screen

Controls outside the main menu. "First view" is what fits in the window without scrolling.

| Web page | Buttons and links | Fields and boxes | In the first view | Page height | Target |
|---|---:|---:|---:|---:|---|
| Home | 13 | 0 | 13 | 900 px | as today |
| Offers, table (7 offers) | 10 | 12 | 22 | 900 px | above the list: search, **Filters**, **New offer** and the view |
| An offer | 13 | 18 | 22 | 2059 px | no edit field until **Edit**; at most 8 controls in the first view |
| New offer | 3 | 17 | 10 | 1699 px | 3 fields (link, position, company); the rest folded |
| CV creator, a new CV | 99 | 43 | 40 | form 5576 px | at most 5 controls in the toolbar; **Full name** in the first view |
| CV creator, a saved CV | 112 | 67 | 39 | | the same |
| My CVs (2 CVs) | 9 | 0 | 9 | 900 px | as today |
| My skills, overview | 28 | 2 | 12 | 1905 px | one **Add** for each section |
| My skills, Skills (13 skills) | 23 | 66 | 53 | 1250 px | a readable list; fields only for the skill being edited |

| Desktop page¹ | Buttons | Fields and boxes | Target |
|---|---:|---:|---|
| Offers (list and details on one page) | 23 | 11 | above the list: search, **New offer**, one menu; details in tabs, at most 6 buttons in the open one |
| My skills | 40 | 24 | a list with one **Add** for each section; no form open at the start |
| Settings | 24 | 17 | sections; the first has at most 5 choices |
| New offer | 6 | 9 | 3 fields; the rest folded |

## What distracts

- **CV creator.** Ten controls in one row, two of them for saving: **Save to the app** keeps the CV in the app, **Save CV**
  keeps a copy in this browser. In the same way **Open from the app** stands next to **Saved CVs**. Then come 41 templates:
  the first field to write in, **Full name**, is about 2200 px down, almost three screens below the top.
- **An offer (web).** The edit form with 14 fields is always open, so the facts are read out of input boxes. The stage, the
  most frequent change, is in the side column and needs its own button, unlike in the list, where the choice is enough.
  **Delete offer** stands right next to the main button. Five empty file folders take a third of the page.
- **An offer (desktop).** Facts, stage, reminders, CV, match, description, notes and files follow one another on one long
  page; **Add main CV (PL)** and **Add main CV (EN)** are always there, next to the choice of a CV.
- **New offer (web).** 17 fields, of which two are required; the button that saves is below them all.
- **My skills.** The overview in the web app is easy to read. **Skills** opens five fields for every skill at once. Enter in
  **Add a skill** does nothing: the button below has to be clicked. On the desktop a new skill also needs **Save skills**.
- **Settings (desktop).** The theme stands next to the port, the model of each feature and the list of connected browsers;
  the one **Save** is in the middle of the page and is not for all of them (the AI key has its own).
- **Language.** Opening a Polish CV turns the whole app Polish, and it stays so after leaving the creator.

## The rules

1. **One main action on a screen**, the only filled button, always at the same place (top right, or at the end of a form).
2. **At most five actions in view.** The rest are under **More**, reachable with the keyboard. Nothing is only there as an
   icon without a name.
3. **Read first, edit on demand.** A saved thing is shown as text; fields open with **Edit**, for that thing only.
4. **Only needed fields.** Required ones are open, optional ones folded under **More details** with the number filled in.
   What was opened stays open the next time.
5. **A choice is saved at once** when it can be undone by choosing again (a stage, a theme, a filter). Text is saved with a
   button, and leaving with unsaved text asks first.
6. **Enter does the obvious**: adds the typed skill, saves a short form, opens the first result.
7. **Dangerous actions are apart**: under **More**, last, after a line, and they ask with the name of the thing.
8. **One name for one thing** in both apps (the table below).
9. **Empty parts are short**: one line and one button; an empty folder or section takes no more than that.
10. **The next step is on top**: what waits for the user comes before what is only good to know.
11. **Shortcuts stay.** Everything moved under **More** keeps its shortcut and stays in the desktop's command palette.

### One name for one thing

| Today | Use |
|---|---|
| **Add offer** (web), **Save offer** (desktop) | **Save offer** |
| **Fill in the form** (web), **Fill in** (desktop) | **Fill in** |
| **Open the offer page** (web), **Open the offer** (desktop) | **Open the posting**, because "offer" is also the app's own page |
| **My CVs** (web), **Main CVs** (desktop) | **My CVs** |
| **Save to the app** and **Save CV** | **Save**; the other one is **Keep a copy in this browser** |
| **Open from the app** and **Saved CVs** | **Open**, with the tabs of today's **Saved CVs** window and one for the app's CVs |
| **Account** (desktop menu) | **Home**, as in the web app |

## Where each control moves

Nothing is removed. A control that looks unnecessary is listed under "To decide" and stays until the owner says so.

### CV creator (web)

| Control | Today | Moves to |
|---|---|---|
| Save to the app | toolbar | **Save**, stays in the toolbar |
| Language EN / PL, Download PDF | toolbar | stay |
| Open from the app, Saved CVs | toolbar | one **Open** under **More** |
| Save CV (in this browser) | toolbar | **More**, "Keep a copy in this browser"; for a guest it says why to sign in |
| Load example, Export JSON, Import JSON | toolbar | **More** |
| Clear | toolbar | **More**, last, apart |
| 41 templates | open at the top of the form | the chosen one and 3 suggestions, then **Show all** |
| Accent colour, font, fit to pages, hidden sections | open above the personal data | one folded part **Look**, below the template |
| Empty optional sections | open | folded |

### Offers (web)

| Control | Today | Moves to |
|---|---|---|
| Stage, source, work mode, order | four lists above the table | **Filters**, with the number of active ones and **Clear filters** |
| Stage of an offer | in the row | stays; the same on the offer's page, without **Change stage** (the note opens on demand) |
| The edit form | always open on the offer's page | **Edit** |
| Delete offer | next to the main button | **More**, last |
| Empty file folders | five boxes | one line for each; **Add files** once, with the folder to choose |
| New folder | below the files | **More** of the files |
| The button that prepares a CV for the offer | main button, always | in **CV for this offer**; the main button is the next step |

### Offers (desktop)

| Control | Today | Moves to |
|---|---|---|
| Refresh, Board, filters | above the list | one menu; the search and **New offer** stay |
| Facts, description | one long page | tab **Overview** |
| Choice of a CV, match, drafts, **Add main CV (PL)** / **(EN)** | one long page | tab **CV**; the two buttons become one **Add main CV**, in the offer's language |
| Folders and files | one long page | tab **Files** |
| Notes and stages so far | one long page | tab **Notes and history** |
| Title, company, stage, next reminder | among the rest | always visible above the tabs |

### Settings (desktop)

| Control | Today | Moves to |
|---|---|---|
| Theme, language, start with Windows, notifications, working folder | one long page | **General** |
| Where the AI runs, key, test | one long page | **AI** |
| The model of each feature, path of Claude Code | one long page | **AI**, Advanced |
| Open web app, pairing, extension | one long page | **Web app and extension** |
| Port, connected browsers, **Sign out everywhere** | one long page | **Web app and extension**, Advanced |
| Connect, allow changes, automatic saving | one long page | **Claude** |
| Recent calls | one long page | **Claude**, Advanced |
| Data folder, backup, restore | one long page | **Data and backups**; **Restore** last, apart |
| Check for updates, automatic updates | one long page | **Updates** |

### My skills (both)

| Control | Today | Moves to |
|---|---|---|
| Level, years, last used, note, highlight of every skill | open for all | **Edit** on one skill |
| Add from GitHub, Add from a PDF, Import from CVMaker | three places | one **Add from a file or GitHub** |
| Proposals | always a tab | shown when something waits, with the number |
| Texts in the other language | at every field | one line with the number of missing texts |
| Up, Down, Delete | on every entry | **More** of the entry |

### To decide (the owner)

- **Refresh** on the desktop pages: the app syncs by itself. Keep it only in the command palette?
- **Copy the link** of an offer (desktop), next to **Open the offer**: is it used?
- **Keep a copy in this browser** for someone who is signed in: are two places for CVs still needed?

## Targets of each following change

| Change | Done when |
|---|---|
| CV creator | at most 5 controls in the toolbar (today 10); **Full name** in the first view (today 2200 px down); a new CV saved and downloaded in 3 clicks (today 4) |
| Web offers | 4 controls above the list (today 8); no edit field on the offer's page until **Edit** (today 14); the stage on the page in 2 clicks (today 3); a CV chosen in 2 clicks (today 3) |
| Desktop offers | at most 6 buttons in view with an offer open (today 23 on the page); the stage and the next reminder visible in every tab |
| Desktop settings | at most 5 choices when the page opens (today 24 buttons and 17 fields and boxes); no **Save** for the whole page |
| My skills | no open form when the page opens (desktop today: 24 fields and boxes); a known skill added with Enter in the web app and in 2 clicks on the desktop (today 2 and 3); fields for one skill at a time (web today: 65 for 13 skills) |

The same data and the same window are used to measure again at the end of each change.
