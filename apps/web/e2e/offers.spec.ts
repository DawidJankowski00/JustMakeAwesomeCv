import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// Runs against the real API (SQLite and local storage): see README.
test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

/** A 1×1 PNG, small enough for a test and with a real PNG signature (the API checks it). */
const PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
  'base64',
);

/** A minimal PDF: the API checks the %PDF signature. */
const PDF = Buffer.from(
  '%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n',
);

async function expectNoViolations(page: Page) {
  const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
  expect(
    results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`),
  ).toEqual([]);
}

async function expectNoSeriousViolations(page: Page) {
  const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
  const serious = results.violations.filter(
    (v) => v.impact === 'serious' || v.impact === 'critical',
  );
  expect(
    serious.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`),
  ).toEqual([]);
}

test('offers: add, spot a duplicate, attach a file, move on the board, see statistics', async ({
  page,
}) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;
  const link = `https://example.com/jobs/${suffix}`;

  await page.goto('/offers');
  await page.getByLabel('E-mail').fill(`offers-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Job offers' })).toBeVisible();
  await expect(page.getByText('No offers yet. Add the first one.')).toBeVisible();
  await expectNoSeriousViolations(page);

  // New offer.
  await page.getByRole('link', { name: 'New offer' }).click();
  await page.getByLabel('Offer link').fill(link);
  await page.getByLabel(/Position/).fill('.NET Developer');
  await page.getByLabel(/Company/).fill('Acme E2E');
  await page.getByRole('button', { name: /^More details/ }).click();
  await page.getByLabel('Salary from').fill('15000');
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Save offer' }).click();
  await expect(page.getByRole('heading', { name: '.NET Developer' })).toBeVisible();
  await expectNoSeriousViolations(page);

  // A file uploads through a signed local storage URL, then the API checks it.
  await page.getByRole('button', { name: /^Files/ }).click();
  await page.getByRole('combobox', { name: 'Folder' }).selectOption('Recruitment tasks');
  await page.getByLabel('Add files to Recruitment tasks').setInputFiles({
    name: 'diagram.png',
    mimeType: 'image/png',
    buffer: PNG,
  });
  await expect(page.getByText('diagram.png uploaded.')).toBeVisible();
  const folder = page.getByRole('region', { name: 'Recruitment tasks' });
  await folder.getByRole('button', { name: 'Preview: diagram.png' }).click();
  const image = page.getByRole('dialog').getByRole('img', { name: 'diagram.png' });
  await expect
    .poll(() => image.evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth))
    .toBe(1);
  await page.getByRole('button', { name: 'Close' }).click();

  // PDFs too: the signed link would download the file, so the preview shows it from a blob: URL.
  await page.getByRole('combobox', { name: 'Folder' }).selectOption('CV');
  await page.getByLabel('Add files to CV').setInputFiles({
    name: 'cv.pdf',
    mimeType: 'application/pdf',
    buffer: PDF,
  });
  await expect(page.getByText('cv.pdf uploaded.')).toBeVisible();
  await page
    .getByRole('region', { name: 'CV', exact: true })
    .getByRole('button', { name: 'Preview: cv.pdf' })
    .click();
  await expect(page.getByRole('dialog').locator('iframe[title="cv.pdf"]')).toHaveAttribute(
    'src',
    /^blob:/,
  );
  await page.getByRole('button', { name: 'Close' }).click();

  // The fields open only with Edit.
  await page.getByRole('button', { name: 'Edit', exact: true }).click();
  await expect(page.getByLabel('Offer link')).toBeFocused();
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Cancel' }).click();

  // Choosing a stage is enough: on the offer's page and, with no other click, in its row of the list.
  await page
    .getByRole('combobox', { name: 'Stage', exact: true })
    .selectOption({ label: 'HR contact' });
  await expect(page.getByText('".NET Developer" moved to HR contact.')).toBeVisible();
  await page.getByRole('link', { name: 'All offers' }).click();
  await page
    .getByRole('combobox', { name: 'Stage of .NET Developer' })
    .selectOption({ label: 'Applied' });
  await expect(page.getByText('".NET Developer" moved to Applied.')).toBeVisible();

  await page.getByRole('button', { name: 'Filters' }).click();
  await page.getByRole('combobox', { name: 'Stage', exact: true }).selectOption('inProgress');
  await expect(page.getByText('No offers match the filters.')).toBeVisible();
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Clear filters' }).click();
  await expect(page.getByRole('link', { name: '.NET Developer' })).toBeVisible();

  // The same link again is reported as a duplicate while typing.
  await page.getByRole('link', { name: 'New offer' }).click();
  await page.getByLabel('Offer link').fill(link);
  await expect(page.getByRole('status', { name: 'Possible duplicates' })).toContainText(
    '.NET Developer — Acme E2E',
  );

  // Board: move the card to the next stage with the keyboard.
  await page.goto('/offers/board');
  const applied = page.getByRole('region', { name: 'Applied', exact: true });
  const card = applied.getByRole('button', { name: 'Move .NET Developer' });
  await expect(card).toBeVisible();
  await expectNoSeriousViolations(page);
  await card.focus();
  // Each key waits for the board's spoken announcement: on a busy runner an arrow pressed before the
  // columns are measured is ignored, and the card is dropped where it was. Once measured, the card
  // is announced over its own column.
  await page.keyboard.press('Space');
  await expect(page.getByText('.NET Developer is over the Applied column.')).toBeAttached();
  await page.keyboard.press('ArrowRight');
  await expect(page.getByText('.NET Developer is over the HR contact column.')).toBeAttached();
  const saved = page.waitForResponse(
    (response) => response.url().endsWith('/stage') && response.request().method() === 'POST',
  );
  await page.keyboard.press('Space');
  expect((await saved).ok()).toBe(true);
  // The keyboard focus stays on the moved card.
  await expect(
    page
      .getByRole('region', { name: 'HR contact' })
      .getByRole('button', { name: 'Move .NET Developer' }),
  ).toBeFocused();
  await expect(
    page.getByRole('region', { name: 'HR contact' }).getByRole('link', { name: '.NET Developer' }),
  ).toBeVisible();

  // The change is stored: it survives a reload and shows in the statistics.
  await page.reload();
  await expect(
    page.getByRole('region', { name: 'HR contact' }).getByRole('link', { name: '.NET Developer' }),
  ).toBeVisible();
  await page.getByRole('link', { name: 'Statistics' }).click();
  await expect(page.getByRole('heading', { name: 'Statistics' })).toBeVisible();
  const funnel = page.getByRole('region', { name: 'Recruitment funnel' });
  await expect(funnel.getByRole('row', { name: /HR contact/ })).toContainText('1');
  await expectNoSeriousViolations(page);
});

test('offers: choose a saved CV when adding an offer, and change it later', async ({ page }) => {
  test.slow();
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

  await page.goto('/cvs');
  await page.getByLabel('E-mail').fill(`cv-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByRole('button', { name: 'New CV' }).click();
  await page.getByRole('textbox', { name: 'CV name' }).fill('Backend CV');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 2.')).toBeVisible();

  await page.goto('/offers/new');
  await page.getByLabel(/Position/).fill('.NET Developer');
  await page.getByLabel(/Company/).fill('Acme CV');
  await page.getByRole('button', { name: /^More details/ }).click();
  await page
    .getByRole('combobox', { name: 'CV for this offer' })
    .selectOption({ label: 'Backend CV, version 2 (EN)' });
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Save offer' }).click();

  // The offer remembers the version. Its PDF is printed into the CV folder when the API has the built
  // web app to print from; without it the page says so, and the choice stays.
  const card = page.getByRole('region', { name: 'CV for this offer' });
  await expect(card.getByText('Backend CV v2', { exact: true })).toBeVisible();
  const added = card.getByText(/The PDF is in the CV folder\./);
  const failed = card.getByText(/The PDF was not added\./);
  await expect(added.or(failed)).toBeVisible({ timeout: 45_000 });
  const printed = await added.isVisible();
  await page.getByRole('button', { name: /^Files/ }).click();
  const files = page
    .getByRole('region', { name: 'CV', exact: true })
    .getByText(/Backend CV v2.*\.pdf/);
  await expect(files).toHaveCount(printed ? 1 : 0);
  await expectNoSeriousViolations(page);

  // Removing the CV keeps the file; the same CV again adds no second one.
  await card.getByRole('button', { name: 'Remove the CV' }).click();
  await expect(card.getByText('No CV chosen')).toBeVisible();
  await expect(files).toHaveCount(printed ? 1 : 0);
  await card
    .getByRole('combobox', { name: 'Choose a saved CV' })
    .selectOption({ label: 'Backend CV, version 2 (EN)' });
  await expect(card.getByText(/CV saved\./)).toBeVisible();
  await expect(added.or(failed)).toBeVisible({ timeout: 45_000 });
  await expect(files).toHaveCount(printed ? 1 : 0);
});

test('offers: fill in a new offer from its pasted text with AI', async ({ page }) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

  await page.goto('/offers/new');
  await page.getByLabel('E-mail').fill(`ai-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'New offer' })).toBeVisible();

  // The local API answers with its development stand-in: no AI key or external call.
  await page.getByRole('button', { name: 'Fill in from the offer text' }).click();
  await page
    .getByLabel('Offer text', { exact: true })
    .fill(`Kotlin Developer ${suffix}\nFully remote, Kotlin and Docker.`);
  await page.getByRole('button', { name: 'Fill in', exact: true }).click();
  await expect(page.getByText(/Filled in \d+ fields from the offer/)).toBeVisible();
  await expect(page.getByLabel(/Position/)).toHaveValue(`Kotlin Developer ${suffix}`);
  await expect(page.getByLabel('Work mode')).toHaveValue('Remote');
  await expect(page.getByText('Skills in the offer: Docker')).toBeVisible();
  await expectNoSeriousViolations(page);

  await page.getByLabel(/Company/).fill('Acme AI');
  await page.getByRole('button', { name: 'Save offer' }).click();
  await expect(page.getByRole('heading', { name: `Kotlin Developer ${suffix}` })).toBeVisible();
});

test('offers: an offer saved by hand takes 2 clicks and 2 fields', async ({ page }) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;
  await page.goto('/offers');
  await page.getByLabel('E-mail').fill(`short-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Job offers' })).toBeVisible();

  await page.getByRole('link', { name: 'New offer' }).click();
  await expect(page.getByRole('textbox')).toHaveCount(3);
  await expectNoViolations(page);
  await page.getByLabel(/Position/).fill('Short Form Developer');
  await page.getByLabel(/Company/).fill('Acme');
  await page.getByRole('button', { name: 'Save offer' }).click();
  await expect(page.getByRole('heading', { name: 'Short Form Developer' })).toBeVisible();

  // Files: empty folders take one line each; the new folder is chosen for the next files.
  await page.getByRole('button', { name: /^Files/ }).click();
  await page.getByRole('button', { name: 'More: files' }).click();
  await expectNoViolations(page);
  await page.getByRole('menuitem', { name: 'New folder' }).click();
  await page.getByLabel('Folder name').fill('Contracts');
  await page.keyboard.press('Enter');
  await expect(page.getByLabel('Add files to Contracts')).toBeAttached();
  await expect(page.getByRole('region', { name: 'Contracts' })).toContainText('No files');
  await expectNoViolations(page);
});
