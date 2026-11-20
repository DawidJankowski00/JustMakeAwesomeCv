import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// Runs against the real API, SQL Server and Azurite: see the integration workflow and README.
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
  await page.getByLabel('Salary from').fill('15000');
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Add offer' }).click();
  await expect(page.getByRole('heading', { name: '.NET Developer' })).toBeVisible();
  await expectNoSeriousViolations(page);

  // A file goes straight from the browser to Blob Storage (Azurite), then the API checks it.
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

  // The same link again is reported as a duplicate while typing.
  await page.getByRole('link', { name: 'All offers' }).click();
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

test('offers: fill in a new offer from its pasted text with AI', async ({ page }) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

  await page.goto('/offers/new');
  await page.getByLabel('E-mail').fill(`ai-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'New offer' })).toBeVisible();

  // The local API answers with its development stand-in: no AI key or external call.
  await page
    .getByLabel('Offer text', { exact: true })
    .fill(`Kotlin Developer ${suffix}\nFully remote, Kotlin and Docker.`);
  await page.getByRole('button', { name: 'Fill in the form' }).click();
  await expect(page.getByText(/Filled in \d+ fields from the offer/)).toBeVisible();
  await expect(page.getByLabel(/Position/)).toHaveValue(`Kotlin Developer ${suffix}`);
  await expect(page.getByLabel('Work mode')).toHaveValue('Remote');
  await expect(page.getByText('Skills in the offer: Docker')).toBeVisible();
  await expectNoSeriousViolations(page);

  await page.getByLabel(/Company/).fill('Acme AI');
  await page.getByRole('button', { name: 'Add offer' }).click();
  await expect(page.getByRole('heading', { name: `Kotlin Developer ${suffix}` })).toBeVisible();
});
