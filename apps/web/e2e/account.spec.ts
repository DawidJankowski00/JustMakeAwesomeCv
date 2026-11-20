import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// Runs against the real API (Development environment, SQL Server, Azurite): see the integration
// workflow. Without E2E_API_URL the dev server has no API to proxy to.
test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

async function expectNoSeriousViolations(page: Page) {
  const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
  const serious = results.violations.filter(
    (v) => v.impact === 'serious' || v.impact === 'critical',
  );
  expect(
    serious.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`),
  ).toEqual([]);
}

async function signIn(page: Page, email: string) {
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.getByLabel('E-mail').fill(email);
  await page.getByRole('button', { name: 'Sign in' }).click();
}

const uniqueEmail = (prefix: string) =>
  `${prefix}-${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}@example.com`;

test('a signed-in user creates, saves, restores and promotes a CV', async ({ page }) => {
  await page.goto('/cvs');
  await signIn(page, uniqueEmail('cv'));
  await expect(page.getByRole('heading', { name: 'My CVs' })).toBeVisible();
  await expectNoSeriousViolations(page);

  await page.getByRole('button', { name: 'New CV' }).click();
  const cvName = page.getByRole('textbox', { name: 'CV name' });
  await expect(cvName).toHaveValue('Untitled CV');
  await expectNoSeriousViolations(page);
  await cvName.fill('E2E CV');
  await page.getByLabel('Full name').fill('Ada Lovelace');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 2.')).toBeVisible();

  await page.getByLabel('Full name').fill('Ada King');
  await page.keyboard.press('Control+s');
  await expect(page.getByText('Saved as version 3.')).toBeVisible();

  // The CV survives a reload: it comes from the API, not from the browser.
  await page.reload();
  await expect(page.getByLabel('Full name')).toHaveValue('Ada King');
  await expect(page.getByRole('status').filter({ hasText: 'Saved' })).toBeVisible();

  await page
    .getByRole('link', { name: /My CVs/ })
    .first()
    .click();
  await expect(page.getByRole('link', { name: 'E2E CV' })).toBeVisible();
  await page.getByRole('button', { name: 'Versions: E2E CV' }).click();
  const dialog = page.getByRole('dialog', { name: 'Versions of "E2E CV"' });
  await dialog.getByRole('button', { name: /Version 2/ }).click();
  await expect(dialog.locator('iframe').contentFrame().locator('.sheet').first()).toContainText(
    'Ada Lovelace',
  );
  await expectNoSeriousViolations(page);
  await dialog.getByRole('button', { name: 'Restore this version' }).click();
  await expect(page.getByText('Version 2 restored as version 4.')).toBeVisible();
  await dialog.getByRole('button', { name: 'Close' }).click();

  await page.getByRole('button', { name: 'Make main: E2E CV' }).click();
  await expect(
    page.getByRole('region', { name: 'Main CVs' }).getByRole('link', { name: 'E2E CV' }),
  ).toBeVisible();

  // On a phone the CV table scrolls inside its box; the page itself does not scroll sideways.
  await page.setViewportSize({ width: 375, height: 812 });
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
});

test('CVs made in guest mode move to the account after signing in', async ({ page }) => {
  await page.goto('/editor');
  await page.getByRole('button', { name: 'EN', exact: true }).click();
  await page.getByLabel('Full name').fill('Guest Person');
  // Leaving the editor writes the pending change to IndexedDB at once.
  await page.getByRole('link', { name: 'Sign in to keep CVs in the cloud' }).click();

  await signIn(page, uniqueEmail('guest'));
  await expect(page.getByText(/CVs saved in this browser \(guest mode\): 1\./)).toBeVisible();
  await page.getByRole('button', { name: 'Move to my account' }).click();

  await expect(page.getByText('CVs moved to your account: 1.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Guest Person' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Move to my account' })).toHaveCount(0);
});
