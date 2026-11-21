import { readFileSync } from 'node:fs';
import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// Runs against the real API, SQL Server and Azurite: see the integration workflow and README.
test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

/** The CVMaker sample shared with the API import tests. */
const SAMPLE = readFileSync(
  new URL('../../../tests/fixtures/cvmaker/sample-pl.json', import.meta.url),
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

test('tailor a CV to an offer with facts from the profile and save it', async ({ page }) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

  await page.goto('/profile?section=import');
  await page.getByLabel('E-mail').fill(`tailor-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByLabel('CVMaker JSON file').setInputFiles({
    name: 'sample-pl.json',
    mimeType: 'application/json',
    buffer: SAMPLE,
  });
  await page.getByRole('button', { name: 'Import' }).click();
  await expect(page.getByText('Import finished.')).toBeVisible();

  // An offer that names technologies of the sample.
  await page.goto('/offers/new');
  await page.getByLabel(/Position/).fill(`.NET Developer ${suffix}`);
  await page.getByLabel(/Company/).fill('Acme Tailor');
  await page.getByLabel('Description').fill('We need C#, Docker and Kubernetes. Fully remote.');
  await page.getByRole('button', { name: 'Add offer' }).click();
  await expect(page.getByRole('heading', { name: `.NET Developer ${suffix}` })).toBeVisible();

  // The local API answers with its development stand-in: no AI key or external call.
  await page.getByRole('link', { name: 'Tailor CV' }).click();
  await page.getByRole('button', { name: 'Propose a tailored CV' }).click();
  await expect(page.getByRole('heading', { name: /^Match with the offer: \d+%$/ })).toBeVisible();
  await expect(page.getByText(/There is no base CV yet/)).toBeVisible();
  const experience = page.getByRole('region', { name: 'Experience' });
  await expect(experience.getByText('Programista (freelance) — Firma Przykładowa')).toBeVisible();
  await expectNoSeriousViolations(page);

  await page.getByLabel('Name of the new CV').fill(`Tailored ${suffix}`);
  await page.getByRole('button', { name: 'Save as a new CV' }).click();

  // The new CV opens in the editor, which shows its interface in the CV's language (Polish here).
  await expect(page).toHaveURL(/\/editor\/[0-9a-f-]{36}$/);
  await expect(page.getByRole('textbox', { name: 'Nazwa CV' })).toHaveValue(`Tailored ${suffix}`);
  await expect(page.getByLabel('Imię i nazwisko')).toHaveValue('');
  await expect(page.getByLabel('Stanowisko').first()).toHaveValue('Programista (freelance)');
});
