# JustMakeAwsomeCv web app — user guide

The web app builds CVs and keeps your job search in one place: job offers with their recruitment stages and files, the
profile library your CVs are built from, CVs tailored to an offer by AI, and statistics. It works in any current
browser, in English or Polish.

## Without an account (guest mode)

Open the app and choose **Continue without an account**, or **Guest editor** in the menu.

- The editor has 41 templates and a live A4 preview. Fill in the sections on the left. The preview follows as you type.
- Your CV is kept in this browser only. Nothing is sent to a server, and the editor works offline once it has loaded.
- **Export JSON** saves the CV as a file you can import later, here or in CVMaker. **Import JSON** opens one.
- **Download PDF** opens the browser's print dialog. Choose **Save as PDF** as the printer.

## Sign in

Choose **Sign in** and sign in with your Microsoft, Google or e-mail account. It is the same account as in the desktop
app and the browser extension.

If you made CVs as a guest in this browser, **My CVs** offers to move them to your account (**Move to my account**).
They then appear on every device.

## CVs

**My CVs** lists the CVs in your account.

- **New CV** opens the editor. **Save** keeps a new version each time. Changes you have not saved yet are kept in the
  browser and restored if the tab closes.
- **Versions** shows every saved version: who made it (you, the AI, an import or a restore), a preview, and **Restore
  this version**. A restore makes a new version, so nothing is lost.
- **Main CVs:** choose one main CV in Polish and one in English (**Make main**). They are the starting point for CVs
  tailored to offers, and the desktop app can put them into an offer's folder.
- If the same CV was changed in another window or on another device, saving asks whether to keep yours as a new version
  or load the latest one.

## Profile library

**Profile** holds the facts your CVs are built from: skills (from a catalogue of technologies), positions with separate
bullets, projects with their elements, certificates, education and languages. AI only ever chooses from these facts.

To start quickly, the import reads a CV saved from CVMaker (or exported from the editor) as JSON and adds its positions,
projects, skills, certificates, education and languages to the library; personal data and the photo are not imported.
**Replace the current library** clears the library first; CVs made earlier keep their own copy.

## Offers

**Offers** shows your job offers as a **Table** or a **Board** (columns by recruitment stage).

- **Add an offer:** **New offer** (or Ctrl+N), or paste a job link anywhere on the page (Ctrl+V). While you type, the app
  warns if the offer is already saved, or if a similar position at the same company is.
- **Fill in from the offer text:** paste the whole text of the offer. AI reads the position, company, location, salary
  and skills, and fills in the fields you left empty. Check them before saving.
- **Search, filter and sort** by stage, portal, work mode, last change, application date, company or position.
- **Change the stage** from the table, by dragging a card on the board, or on the offer's page (with an optional note).
  On the board you can also move a card with the keyboard: focus its handle, press Space, move it with the arrow keys
  and press Space again.
- **The offer's page** shows its details, the **Timeline** of stage changes, and its **Files**: drop files or choose
  **Add files** (PDF, DOCX, ZIP, PNG, JPG, TXT, MD and EML, up to 25 MB each), group them in folders, preview, download or
  delete them. Files added in the desktop app appear here too, and the other way round.

## Tailor a CV to an offer

On an offer's page choose **Tailor CV**.

1. Choose the base CV (by default your main CV in the offer's language) and the CV language.
2. **Propose a tailored CV.** AI chooses positions, bullets, projects, skills and certificates from your profile
   library, and writes a short headline and summary. It never adds facts that are not in your profile; the server
   checks every proposal.
3. Review the result:
   - the **match** with the offer: skills you have, required skills you do not have, and nice-to-haves you do not have;
   - **Check these sentences:** any sentence that names a technology your profile does not have;
   - **Changes:** for each section, the base CV next to the tailored one. Keep either.
4. **Save as a new CV.** The base CV does not change.

AI has a daily limit shared by all users. When it is used up, the app says when AI is available again; everything else
keeps working.

## Statistics

**Statistics** shows your recruitment funnel (how many applications reached each stage), offers by their current stage,
the response rate, and the average time spent in each stage.

## Your data

- Your offers, files, profile and CVs are visible only to you. The server checks the account on every request, and the
  database checks it again.
- Offer text and files are kept as data: the app never runs them or shows them as a web page.
- Offer text sent to AI is processed by the AI service (Google Gemini) to fill in the form or tailor a CV.
- Signing out removes the sign-in from this browser. CVs made in guest mode stay in this browser until you clear its
  site data.

## Keyboard

| Keys          | Where       | Action                         |
| ------------- | ----------- | ------------------------------ |
| Ctrl+N        | Offers      | New offer                      |
| Ctrl+V        | Offers      | Add an offer from a job link   |
| Space, arrows | Offer board | Pick up, move and drop a card  |
| Escape        | Offer board | Cancel moving a card           |
