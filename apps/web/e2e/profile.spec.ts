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
  await page.getByRole('link', { name: 'Add from a file or GitHub' }).click();
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Import from CVMaker' }).click();
  await page.getByLabel('CVMaker JSON file').setInputFiles({
    name: 'sample-pl.json',
    mimeType: 'application/json',
    buffer: SAMPLE,
  });
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Import', exact: true }).click();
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
  await expect(page.getByRole('button', { name: 'Edit C#', exact: true })).toBeVisible();
  await page.getByLabel('Add a skill').fill('ts');
  await page.getByRole('button', { name: /^Add TypeScript/ }).click();
  await expect(page.getByText('"TypeScript" added.')).toBeVisible();

  // Its fields open on demand, for this skill only.
  await page.getByRole('button', { name: 'Edit TypeScript' }).click();
  const skill = page.getByRole('form', { name: 'Edit: TypeScript' });
  await skill.getByLabel('Years').fill('3');
  await expectNoSeriousViolations(page);
  await skill.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('"TypeScript" saved.')).toBeVisible();

  await page.reload();
  await expect(page.getByRole('listitem').filter({ hasText: 'TypeScript' })).toContainText(
    'years: 3',
  );

  // On a phone the page does not scroll sideways.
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

  // A known skill with one click (into the field) and Enter, found by its alias and saved at once.
  await page.getByLabel('Add a skill').click();
  await page.keyboard.type('k8s');
  await page.keyboard.press('Enter');
  await expect(page.getByText('"Kubernetes" added.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Skills (1)' })).toBeVisible();

  // A certificate that is past its date.
  await page.getByRole('link', { name: 'Add certificate' }).click();
  const form = page.getByRole('form', { name: 'New certificate' });
  await form.getByLabel('Certificate').fill('AZ-204');
  await form.getByLabel('Issuer').fill('Microsoft');
  await form.getByRole('button', { name: 'More details' }).click();
  await form.getByLabel('Expires').fill('2020-05-31');
  await expectNoSeriousViolations(page);
  await form.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('"AZ-204" saved.')).toBeVisible();
  // The only entry cannot be moved; the keyboard goes through its menu and closes it.
  const entryMenu = page.getByRole('button', { name: 'More: AZ-204' });
  await entryMenu.click();
  await expect(page.getByRole('menuitem', { name: 'Move up' })).toBeDisabled();
  await page.keyboard.press('End');
  await expect(page.getByRole('menuitem', { name: 'Delete' })).toBeFocused();
  await expectNoSeriousViolations(page);
  await page.keyboard.press('Escape');
  await expect(entryMenu).toBeFocused();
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

test('my skills: a project from GitHub is checked, corrected and saved', async ({ page }) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;
  const repository = {
    account: 'ada',
    name: 'budget',
    url: 'https://github.com/ada/budget',
    description: 'Splits bills between roommates',
    language: 'C#',
    topics: ['bills'],
    stars: 3,
    isFork: false,
    isArchived: false,
    createdAt: null,
    pushedAt: null,
    projectId: null,
  };
  // No test asks GitHub or a model: these two answers are made here, the rest is the real API.
  await page.route('**/api/v1/github/ada/repositories', (route) =>
    route.fulfill({ json: { account: 'ada', repositories: [repository], truncated: false } }),
  );
  await page.route('**/api/v1/ai/github/ada/repositories/budget/describe', (route) =>
    route.fulfill({
      json: {
        repository,
        descriptionPl: 'Dzieli rachunki między współlokatorów.',
        descriptionEn: 'Splits bills between roommates.',
        elements: [
          {
            textPl: 'Testy integracyjne',
            textEn: 'Integration tests',
            kind: 'Quality',
            source: 'Readme',
            evidence: 'Every endpoint has integration tests',
          },
        ],
        technologies: [{ skillId: crypto.randomUUID(), name: 'C#', source: 'Languages' }],
        warnings: [{ code: 'technology_not_in_repository', text: 'Kubernetes' }],
        readmeTruncated: false,
        source: { provider: 'Gemini', model: 'm', promptVersion: 'v', cached: false },
      },
    }),
  );

  await page.goto('/profile?section=import');
  await page.getByLabel('E-mail').fill(`github-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByRole('button', { name: 'Add from GitHub' }).click();
  await page.getByLabel('GitHub account').fill('ada');
  await page.getByRole('button', { name: 'Show repositories' }).click();
  await expectNoSeriousViolations(page);
  await page.getByRole('button', { name: 'Describe with AI: budget' }).click();
  await expect(page.getByText('“Every endpoint has integration tests”')).toBeVisible();
  await expectNoSeriousViolations(page);

  const form = page.getByRole('form', { name: 'Project from budget' });
  await form.getByLabel('Description (English)').fill('Splits household bills.');
  await form.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('"budget" saved.')).toBeVisible();

  // An ordinary project of the library, with what the user corrected.
  await page.goto('/profile?section=projects');
  await page.getByRole('button', { name: 'Edit budget' }).click();
  const edit = page.getByRole('form', { name: 'Edit: budget' });
  await expect(edit.getByLabel('Description (English)')).toHaveValue('Splits household bills.');
  await expect(edit.getByLabel('Element 1 (English)')).toHaveValue('Integration tests');
  await edit.getByRole('button', { name: /^More details/ }).click();
  await expect(edit.getByLabel(/Public project/)).toBeChecked();

  await page.setViewportSize({ width: 375, height: 812 });
  await page.goto('/profile?section=import');
  await page.getByRole('button', { name: 'Add from GitHub' }).click();
  await page.getByLabel('GitHub account').fill('ada');
  await page.getByRole('button', { name: 'Show repositories' }).click();
  await expect(page.getByRole('link', { name: 'budget' })).toBeVisible();
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
});
