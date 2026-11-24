# Accessibility and performance

The state before release 1.0 (2026-11-23), what pins it, and what is left. The target is WCAG 2.2 level AA.

## Accessibility

### Web app

- **Automated checks (axe-core in Playwright):**
  - The pages a guest sees (landing, guest editor, sign-in) must have no violations at any impact. They are checked at a
    desktop width and at a phone width (375 px), where nothing may be wider than the screen (`e2e/a11y.spec.ts`).
  - Every signed-in page is checked for serious and critical violations during its end-to-end test, against the real
    API: CVs, versions, offers (table, board, new offer, offer page with files), statistics, the profile library and CV
    tailoring.
  - Fixed in this pass: the guest editor had no level-one heading (it now has one for screen readers).
- **Keyboard:** every action works from the keyboard. On the offer board a card is picked up with Space or Enter, moved
  with the arrow keys and dropped with Space or Enter (Escape cancels); each step is announced to screen readers.
- **Preview frames:** the CV preview frame has an accessible name; the filled-in example is hidden from assistive
  technology and out of the tab order.
- **Language:** the page language (`<html lang>`) follows the interface language on every page, so screen readers use
  the right voice. Fixed in this pass: outside the editor it stayed English for a Polish interface.
- The web app has a light theme only.

### Browser extension

The popup and the options page are checked with axe-core (all impacts) in the extension's end-to-end tests. The button
on portal pages is a real button, reachable with Tab and with the Alt+Shift+S shortcut.

### Desktop app

- Every input, picker and image button has a name or hint for screen readers (`SemanticProperties`).
- Light and dark themes follow the system or the setting; the command palette (Ctrl+K) and the keyboard shortcuts in
  the user guide reach every page.
- **Not checked yet:** a pass with Narrator and Accessibility Insights on Windows and VoiceOver on macOS. It needs the
  app on screen, together with the Appium smoke tests.

## Performance

### Web app

The production build, measured in Chrome with `vite preview`. "Slow phone" means a 375 px screen, the CPU slowed down 4×,
1.6 Mb/s and 150 ms latency.

| Page          | Transferred | LCP desktop | LCP slow phone | CLS   |
| ------------- | ----------- | ----------- | -------------- | ----- |
| Landing (`/`) | 158 kB      | 176 ms      | 1.7 s          | 0     |
| Guest editor  | 251 kB      | 388 ms      | 2.9 s          | 0.026 |
| Sign-in       | 158 kB      | 164 ms      | 1.7 s          | 0     |

- Every route except the landing page is loaded on demand. The first load is about 155 kB of compressed JavaScript and
  CSS.
- **Left as is:** the guest editor on a slow phone is above the 2.5 s LCP target. It loads the CV schema (zod) to check
  CVs kept in the browser, and the styles of all 41 templates. Loading only the chosen template's styles is the next
  step if phone use grows.

### API

A light k6 load test (`tests/load`) runs signed-in users who read their pipeline, search, sync from the start and add
offers. On a developer machine, 20 virtual users without pauses made 470 requests a second with no failures. The 95th
percentile was 33 ms for reads, 102 ms for writes and 112 ms for sync pages.

### Desktop app

Offers are read from the local SQLite copy, so lists and search do not wait for the network; sync runs in the
background. The start time and memory use have not been measured on a slower machine yet.
