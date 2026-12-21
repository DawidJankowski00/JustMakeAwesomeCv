import { readFileSync } from 'node:fs';
import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// Runs against the real API (SQLite and local storage): see README.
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

/** Signs in as a new user, fills the profile library from the sample and adds an offer. */
async function profileAndOffer(page: Page, suffix: string) {
  await page.goto('/profile?section=import');
  await page.getByLabel('E-mail').fill(`tailor-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByRole('button', { name: 'Import from CVMaker' }).click();
  await page.getByLabel('CVMaker JSON file').setInputFiles({
    name: 'sample-pl.json',
    mimeType: 'application/json',
    buffer: SAMPLE,
  });
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByText('Import finished.')).toBeVisible();

  // An offer that names technologies of the sample.
  await page.goto('/offers/new');
  await page.getByLabel(/Position/).fill(`.NET Developer ${suffix}`);
  await page.getByLabel(/Company/).fill('Acme Tailor');
  await page.getByRole('button', { name: /^More details/ }).click();
  await page.getByLabel('Description').fill('We need C#, Docker and Kubernetes. Fully remote.');
  await page.getByRole('button', { name: 'Save offer' }).click();
  await expect(page.getByRole('heading', { name: `.NET Developer ${suffix}` })).toBeVisible();
}

const uniqueSuffix = () => `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

test('tailor a CV to an offer with facts from the profile and save it', async ({ page }) => {
  const suffix = uniqueSuffix();
  await profileAndOffer(page, suffix);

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

test('compare with a base CV, keep its version of a section and save', async ({ page }) => {
  const suffix = uniqueSuffix();
  await profileAndOffer(page, suffix);
  const offerUrl = page.url();

  // A base CV in English with a position the profile does not have.
  const sample = JSON.parse(SAMPLE.toString('utf8')) as Record<string, unknown>;
  const base = {
    ...sample,
    settings: { ...(sample.settings as object), lang: 'en' },
    personal: { ...(sample.personal as object), fullName: 'Ada Lovelace' },
    experience: [
      {
        role: 'Tester',
        company: 'Old Corp',
        start: '2020',
        end: '2021',
        description: '- Manual tests',
      },
    ],
  };
  await page.goto('/cvs');
  await page.getByRole('button', { name: 'New CV' }).click();
  await page.getByLabel('Import JSON').setInputFiles({
    name: 'base.json',
    mimeType: 'application/json',
    buffer: Buffer.from(JSON.stringify(base)),
  });
  await expect(page.getByLabel('Full name')).toHaveValue('Ada Lovelace');
  await page.getByRole('textbox', { name: 'CV name' }).fill(`Base ${suffix}`);
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 2.')).toBeVisible();

  await page.goto(`${offerUrl}/tailor`);
  await page
    .getByRole('combobox', { name: 'Base CV' })
    .selectOption({ label: `Base ${suffix} (EN)` });
  await page.getByRole('combobox', { name: 'CV language' }).selectOption({ label: 'English' });
  await page.getByRole('button', { name: 'Propose a tailored CV' }).click();
  await expect(page.getByRole('heading', { name: /^Match with the offer: \d+%$/ })).toBeFocused();
  await expect(page.getByText(/There is no base CV yet/)).toBeHidden();

  // The base CV's position is left out (<del>), the profile's is added (<ins>).
  const experience = page.getByRole('region', { name: 'Experience' });
  await expect(experience.getByText('Tester — Old Corp')).toBeVisible();
  await expect(experience.locator('del').first()).toContainText('Manual tests');
  await expect(experience.getByText('Programista (freelance) — Firma Przykładowa')).toBeVisible();
  await expect(experience.locator('ins').first()).toBeVisible();
  const keepBase = experience.getByRole('radio', { name: 'Base CV' });
  await keepBase.check();
  await expect(keepBase).toBeChecked();
  await expect(experience.getByRole('radio', { name: 'Tailored' })).not.toBeChecked();
  await expectNoSeriousViolations(page);

  await page.getByLabel('Name of the new CV').fill(`Tailored ${suffix}`);
  await page.getByRole('button', { name: 'Save as a new CV' }).click();

  // The new CV keeps the base CV's personal data and, as chosen, its experience.
  await expect(page).toHaveURL(/\/editor\/[0-9a-f-]{36}$/);
  await expect(page.getByRole('textbox', { name: 'CV name' })).toHaveValue(`Tailored ${suffix}`);
  await expect(page.getByLabel('Full name')).toHaveValue('Ada Lovelace');
  const sheet = page.locator('iframe').first().contentFrame().locator('.sheet').first();
  await expect(sheet).toContainText('Old Corp');
  await expect(sheet).not.toContainText('Firma Przykładowa');
});
