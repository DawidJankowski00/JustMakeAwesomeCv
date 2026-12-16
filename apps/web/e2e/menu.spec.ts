import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

const menu = (page: Page) => page.getByRole('navigation', { name: 'Main navigation' });
const open = (page: Page, name: string) => menu(page).getByRole('link', { name }).click();

async function violations(page: Page) {
  const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
  return results.violations.map(
    (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
  );
}

/** The creator takes the language of the CV: English for these tests. */
async function creatorInEnglish(page: Page) {
  await page.getByRole('button', { name: 'EN', exact: true }).click();
  await expect(page.getByLabel('Full name')).toBeVisible();
}

test('a guest goes from the home page to the creator and back, and the CV stays', async ({
  page,
}) => {
  await page.goto('/');
  await open(page, 'CV creator');
  await creatorInEnglish(page);
  await expect(menu(page).getByRole('link', { name: 'CV creator' })).toHaveAttribute(
    'aria-current',
    'page',
  );
  await page.getByLabel('Full name').fill('Menu Person');
  // On a wide window the menu and the toolbar stay in place: the form and the preview scroll by themselves.
  expect(
    await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight),
  ).toBeLessThanOrEqual(0);

  await open(page, 'Home');
  await expect(page.getByRole('link', { name: 'Saved job offers' })).toBeVisible();
  await open(page, 'CV creator');
  await expect(page.getByLabel('Full name')).toHaveValue('Menu Person');
});

test('in a narrow window the menu folds behind a button', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 });
  for (const path of ['/', '/editor']) {
    await page.goto(path);
    const toggle = page.getByRole('button', { name: 'Menu' });
    await expect(toggle).toBeVisible();
    await expect(menu(page)).toBeHidden();

    await toggle.focus();
    await page.keyboard.press('Enter');
    await expect(menu(page)).toBeVisible();
    expect(await violations(page)).toEqual([]);
    await page.keyboard.press('Tab');
    await page.keyboard.press('Escape');
    await expect(menu(page)).toBeHidden();
    await expect(toggle).toBeFocused();
  }
});

test('the menu leads a signed-in user through the app', async ({ page }) => {
  test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');
  await page.goto('/cvs');
  await page.getByLabel('E-mail').fill(`menu-${String(Date.now())}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'My CVs' })).toBeVisible();

  await open(page, 'Home');
  await expect(page.getByRole('link', { name: 'Saved job offers' })).toBeVisible();
  await open(page, 'CV creator');
  await creatorInEnglish(page);
  expect(await violations(page)).toEqual([]);
  await open(page, 'Offers');
  await expect(page.getByRole('link', { name: 'New offer' })).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await open(page, 'My skills');
  await expect(page.getByRole('navigation', { name: 'Sections of My skills' })).toBeVisible();
  await open(page, 'Statistics');
  await expect(page).toHaveURL(/\/stats$/);
  await open(page, 'Settings');
  await expect(page).toHaveURL(/\/settings$/);
});

test('the whole menu fits a 1280 px window in both languages', async ({ page }) => {
  test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');
  await page.goto('/cvs');
  await page.getByLabel('E-mail').fill(`wide-${String(Date.now())}@example.com`);
  await page.getByLabel('Display name (optional)').fill('A person with quite a long name');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'My CVs' })).toBeVisible();

  for (const width of [1280, 1536]) {
    await page.setViewportSize({ width, height: 800 });
    for (const language of ['pl', 'en']) {
      await page.locator('header select').selectOption(language);
      await expect(page.locator('header nav')).toBeVisible();
      const overflow = await page.evaluate(
        () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
      );
      expect(overflow, `${language} at ${String(width)}`).toBeLessThanOrEqual(0);
    }
  }
});
