import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

async function expectNoViolations(page: Page) {
  const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
  expect(
    results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`),
  ).toEqual([]);
}

test('a guest opens the creator from the home page', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1, name: 'JustMakeAwesomeCv' })).toBeVisible();
  await expectNoViolations(page);

  await page.getByRole('main').getByRole('link', { name: 'CV creator' }).click();
  await expect(page).toHaveURL(/\/editor$/);
  await expect(page.getByRole('region', { name: /^(CV tools|Narzędzia CV)$/ })).toBeVisible();
});

test('from the home page to the offers, and back to the last changed ones', async ({ page }) => {
  test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');
  await page.goto('/');
  await page.getByRole('main').getByRole('link', { name: 'Saved job offers' }).click();
  await page.getByLabel('E-mail').fill(`home-${String(Date.now())}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/offers$/);

  await page.getByRole('link', { name: 'New offer' }).click();
  await page.getByLabel(/Position/).fill('Home Page Developer');
  await page.getByLabel(/Company/).fill('Acme');
  await page.getByRole('button', { name: 'Save offer' }).click();
  await expect(page.getByRole('heading', { name: 'Home Page Developer' })).toBeVisible();

  await page
    .getByRole('navigation', { name: 'Main navigation' })
    .getByRole('link', { name: 'Home' })
    .click();
  const offer = page.getByRole('region', { name: 'Last changed offers' }).getByRole('link');
  await expect(offer).toHaveText('Home Page Developer');
  await expectNoViolations(page);
  await offer.click();
  await expect(page.getByRole('heading', { name: 'Home Page Developer' })).toBeVisible();
});
