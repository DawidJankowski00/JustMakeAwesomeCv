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

test('profile: import a CVMaker file, edit a position, add a skill by its alias', async ({
  page,
}) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

  await page.goto('/profile');
  await page.getByLabel('E-mail').fill(`profile-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'My skills', level: 1 })).toBeVisible();
  await expect(page.getByText(/No skills yet/)).toBeVisible();
  await expectNoSeriousViolations(page);

  // Import the sample CV into the empty library.
  const sections = page.getByRole('navigation', { name: 'Sections of My skills' });
  await sections.getByRole('link', { name: 'Import from CVMaker' }).click();
  await page.getByLabel('CVMaker JSON file').setInputFiles({
    name: 'sample-pl.json',
    mimeType: 'application/json',
    buffer: SAMPLE,
  });
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Import' }).click();
  await expect(page.getByText('Import finished.')).toBeVisible();
  await expect(page.getByText('Positions: 2', { exact: false })).toBeVisible();

  // The imported position, with its description split into bullets.
  await sections.getByRole('link', { name: 'Experience' }).click();
  const position = 'Programista (freelance) — Firma Przykładowa';
  await expect(page.getByRole('heading', { name: position })).toBeVisible();
  await page.getByRole('button', { name: `Edit ${position}` }).click();
  const form = page.getByRole('form', { name: `Edit: ${position}` });
  await expect(form.getByLabel('Bullet 1 (Polish)')).not.toHaveValue('');
  await expectNoSeriousViolations(page);
  await form.getByRole('button', { name: 'Add bullet' }).click();
  const added = form.getByRole('group').last();
  await added.getByLabel(/\(English\)$/).fill('Added from the E2E test');
  await form.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText(`"${position}" saved.`)).toBeVisible();

  // Saved in the API: still there after a reload.
  await page.reload();
  await page.getByRole('button', { name: `Edit ${position}` }).click();
  await expect(
    form
      .getByRole('group')
      .last()
      .getByLabel(/\(English\)$/),
  ).toHaveValue('Added from the E2E test');
  await form.getByRole('button', { name: 'Cancel' }).click();

  // Skills: the import brought C# and others; "ts" finds TypeScript in the catalogue.
  await sections.getByRole('link', { name: 'Skills' }).click();
  await expect(page.getByRole('rowheader', { name: /^C#/ })).toBeVisible();
  await page.getByLabel('Add a skill').fill('ts');
  await page.getByRole('button', { name: /^Add TypeScript/ }).click();
  await page.getByLabel('Years of TypeScript').fill('3');
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Save skills' }).click();
  await expect(page.getByText('Skills saved.')).toBeVisible();

  await page.reload();
  await expect(page.getByLabel('Years of TypeScript')).toHaveValue('3');

  // On a phone the wide skills table scrolls inside its box; the page itself does not scroll sideways.
  await page.setViewportSize({ width: 375, height: 812 });
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
});

test('my skills: add from the overview, edit an entry and filter everything', async ({ page }) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;

  await page.goto('/profile');
  await page.getByLabel('E-mail').fill(`skills-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Skills (0)' })).toBeVisible();
  await expectNoSeriousViolations(page);

  // A skill in two clicks, found by its alias and saved at once.
  await page.getByLabel('Add a skill').fill('k8s');
  await page.getByRole('button', { name: /^Add Kubernetes/ }).click();
  await expect(page.getByText('"Kubernetes" added.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Skills (1)' })).toBeVisible();

  // A certificate that is past its date.
  await page.getByRole('link', { name: 'Add certificate' }).click();
  const form = page.getByRole('form', { name: 'New certificate' });
  await form.getByLabel('Certificate').fill('AZ-204');
  await form.getByLabel('Issuer').fill('Microsoft');
  await form.getByLabel('Expires').fill('2020-05-31');
  await form.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('"AZ-204" saved.')).toBeVisible();
  await page.reload();
  await expect(page.getByRole('form')).toHaveCount(0);

  const sections = page.getByRole('navigation', { name: 'Sections of My skills' });
  await sections.getByRole('link', { name: 'Overview' }).click();
  await expect(page.getByText('expired 2020-05-31')).toBeVisible();
  await expectNoSeriousViolations(page);

  // Its form opens right from the overview.
  await page.getByRole('link', { name: 'Edit AZ-204' }).click();
  const edit = page.getByRole('form', { name: 'Edit: AZ-204' });
  await edit.getByLabel('Issuer').fill('Microsoft Łódź');
  await edit.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('"AZ-204" saved.')).toBeVisible();
  await sections.getByRole('link', { name: 'Overview' }).click();

  await page.getByLabel('Find in everything').fill('lodz');
  await expect(page.getByText('Found: 1.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Edit AZ-204' })).toBeVisible();
  await expect(page.getByText('Kubernetes')).toBeHidden();
  await page.getByLabel('Find in everything').fill('kub');
  await expect(page.getByText('Kubernetes')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Edit AZ-204' })).toBeHidden();
  await expectNoSeriousViolations(page);
  await page.getByLabel('Find in everything').fill('');

  await page.setViewportSize({ width: 375, height: 812 });
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
});
