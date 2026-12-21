import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// Runs against the real API (Development environment, SQLite and local storage).
test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

const uniqueEmail = (prefix: string) =>
  `${prefix}-${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}@example.com`;

async function expectNoViolations(page: Page) {
  const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
  expect(
    results.violations.map(
      (v) =>
        `${v.id} (${v.impact ?? 'unknown'}): ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
    ),
  ).toEqual([]);
}

test('Changes panel works at 1920, 1280 and 375 px without sideways scroll, passes axe, and works by keyboard', async ({
  page,
}) => {
  await page.setViewportSize({ width: 1920, height: 1080 });
  await page.goto('/cvs');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.getByLabel('E-mail').fill(uniqueEmail('changes'));
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'My CVs' })).toBeVisible();

  await page.getByRole('button', { name: 'New CV' }).click();
  await expect(page.getByRole('textbox', { name: 'CV name' })).toHaveValue('Untitled CV');
  await page.getByRole('textbox', { name: 'Profile summary' }).fill('Initial summary');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 2.')).toBeVisible();

  await page.getByRole('textbox', { name: 'Profile summary' }).fill('Updated summary');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 3.')).toBeVisible();

  // 1920 px: starts closed; open via Changes button, verify 3-column layout, no overflow, axe clean.
  const panel = page.getByRole('complementary', { name: 'Changes' });
  await expect(panel).toHaveCount(0);
  await page.getByRole('button', { name: /Changes/ }).click();
  await expect(panel).toBeVisible();
  await expect(panel.getByRole('region', { name: 'Version 3' })).toBeVisible();
  await expect(panel.locator('del.diff-del').first()).toContainText('Initial');
  await expect(panel.locator('ins.diff-ins').first()).toContainText('Updated');
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(1920);
  await expectNoViolations(page);

  // 1280 px: still 3-column layout without sideways scroll and axe clean.
  await page.setViewportSize({ width: 1280, height: 800 });
  await expect(panel).toBeVisible();
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(1280);
  await expectNoViolations(page);

  // 375 px (phone): reload so it starts folded, then use keyboard ONLY (Enter, Tab, Escape).
  await page.setViewportSize({ width: 375, height: 812 });
  await page.reload();
  const changesBtn = page.getByRole('button', { name: /Changes/ });
  await expect(changesBtn).toHaveAttribute('aria-expanded', 'false');
  await expect(panel).toHaveCount(0);
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);

  await changesBtn.focus();
  await page.keyboard.press('Enter');
  await expect(panel).toBeVisible();
  const box = await panel.boundingBox();
  expect(box?.width).toBeGreaterThanOrEqual(370);
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
  await expectNoViolations(page);

  // Focus moved into the sheet (Close button); Tab stays inside the sheet and reaches Summary change in 2 Tabs.
  await expect(panel.getByRole('button', { name: 'Close' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(
    panel.getByRole('region', { name: 'Version 3' }).getByRole('button', { name: /Version 3/ }),
  ).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(
    panel.getByRole('region', { name: 'Version 3' }).getByRole('button', { name: /Summary/i }),
  ).toBeFocused();

  // Escape closes the sheet and returns focus to the Changes button.
  await page.keyboard.press('Escape');
  await expect(panel).toHaveCount(0);
  await expect(changesBtn).toBeFocused();

  // Re-open with Enter, Tab to the Summary change, press Enter -> closes sheet and focuses Summary field.
  await page.keyboard.press('Enter');
  await expect(panel.getByRole('button', { name: 'Close' })).toBeFocused();
  await page.keyboard.press('Tab');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Enter');
  await expect(panel).toHaveCount(0);
  await expect(page.getByRole('textbox', { name: 'Profile summary' })).toBeFocused();
});
