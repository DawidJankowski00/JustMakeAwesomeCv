import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';
import { readFile } from 'node:fs/promises';

/** Text of the first page of the user's CV in the preview iframe. */
async function previewText(page: Page): Promise<string> {
  const frame = page.locator('iframe.preview-frame').first().contentFrame();
  await frame.locator('.sheet').first().waitFor();
  return frame.locator('.sheet').first().innerText();
}

test.beforeEach(async ({ page }) => {
  page.on('dialog', (dialog) => void dialog.accept());
  await page.goto('/editor');
  await expect(page.getByRole('button', { name: /Download PDF|Pobierz PDF/ })).toBeVisible();
  // Every test starts in English with an empty form.
  await page.getByRole('button', { name: 'EN', exact: true }).click();
});

test('guest builds a CV that is previewed on A4 pages and kept after a reload', async ({
  page,
}) => {
  await page.getByRole('button', { name: 'Load example' }).click();
  await page.getByRole('radio', { name: 'ATS' }).click();
  await page.getByLabel('Full name').fill('Jane <i>Doe</i>');

  await expect.poll(() => previewText(page)).toContain('Jane <i>Doe</i>');
  await expect(page.getByRole('status').filter({ hasText: 'A4' })).toContainText('page');

  await page.reload();
  await expect(page.getByLabel('Full name')).toHaveValue('Jane <i>Doe</i>');
  await expect(page.getByRole('radio', { name: 'ATS' })).toHaveAttribute('aria-checked', 'true');
  await expect.poll(() => previewText(page)).toContain('Jane <i>Doe</i>');
});

test('fit to one page shrinks a two-page CV', async ({ page }) => {
  await page.getByRole('button', { name: 'Load example' }).click();
  await page.getByRole('radio', { name: 'Awesome' }).click();
  const sheets = page.locator('iframe.preview-frame').first().contentFrame().locator('.sheet');
  await expect(sheets).toHaveCount(2);

  await page.getByLabel('Fit to pages').selectOption('1');

  await expect(page.getByRole('status').filter({ hasText: 'A4' })).toContainText('scaled to');
  await expect(sheets).toHaveCount(1);
});

test('exported JSON can be imported again', async ({ page }) => {
  await page.getByLabel('Full name').fill('Round Trip');
  const download = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Export JSON' }).click();
  const file = await (await download).path();
  const exported = JSON.parse(await readFile(file, 'utf8')) as {
    schemaVersion: number;
    personal: { fullName: string };
  };
  expect(exported.schemaVersion).toBe(1);
  expect(exported.personal.fullName).toBe('Round Trip');

  await page.getByRole('button', { name: 'Clear' }).click();
  await expect(page.getByLabel('Full name')).toHaveValue('');
  await page.getByLabel('Import JSON').setInputFiles(file);

  await expect(page.getByLabel('Full name')).toHaveValue('Round Trip');
});

test('Download PDF prints only the CV pages', async ({ page }) => {
  await page.getByLabel('Full name').fill('Print Me');
  await page
    .locator('iframe.preview-frame')
    .first()
    .contentFrame()
    .locator('.sheet')
    .first()
    .waitFor();
  await page.evaluate(() => {
    const frame = document.querySelector<HTMLIFrameElement>('iframe.preview-frame');
    const win = frame?.contentWindow as (Window & { printed?: number }) | null;
    if (win) {
      win.printed = 0;
      win.print = () => {
        win.printed = (win.printed ?? 0) + 1;
      };
    }
  });

  await page.getByRole('button', { name: 'Download PDF' }).click();

  const printed = await page.evaluate(() => {
    const frame = document.querySelector<HTMLIFrameElement>('iframe.preview-frame');
    const win = frame?.contentWindow as (Window & { printed?: number }) | null;
    return { count: win?.printed, title: win?.document.title };
  });
  expect(printed).toEqual({ count: 1, title: 'Print_Me_CV' });
});

for (const path of ['/', '/editor']) {
  test(`${path} has no serious accessibility violations`, async ({ page }) => {
    await page.goto(path);
    await page.locator('main').waitFor();

    const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
    const serious = results.violations.filter(
      (v) => v.impact === 'serious' || v.impact === 'critical',
    );

    expect(
      serious.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`),
    ).toEqual([]);
  });
}
