import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import { chooseFromMore } from './editorMenu';

/** Text of the first page of the user's CV in the preview iframe. */
async function previewText(page: Page): Promise<string> {
  const frame = page.locator('iframe.preview-frame').first().contentFrame();
  await frame.locator('.sheet').first().waitFor();
  return frame.locator('.sheet').first().innerText();
}

/** Full name of the CV stored in IndexedDB (idb-keyval's default database). */
function storedFullName(page: Page): Promise<string | undefined> {
  return page.evaluate(
    () =>
      new Promise<string | undefined>((resolve) => {
        const request = indexedDB.open('keyval-store');
        request.onerror = () => {
          resolve(undefined);
        };
        request.onsuccess = () => {
          const db = request.result;
          const read = db
            .transaction('keyval', 'readonly')
            .objectStore('keyval')
            .get('jmac:cv:current');
          read.onsuccess = () => {
            const value = read.result as { personal?: { fullName?: string } } | undefined;
            db.close();
            resolve(value?.personal?.fullName);
          };
        };
      }),
  );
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
  await chooseFromMore(page, 'Load example');
  await page.getByRole('radio', { name: 'ATS' }).click();
  await page.getByLabel('Full name').fill('Jane <i>Doe</i>');

  await expect.poll(() => previewText(page)).toContain('Jane <i>Doe</i>');
  await expect(page.getByRole('status').filter({ hasText: 'A4' })).toContainText('page');
  await expect.poll(() => storedFullName(page)).toBe('Jane <i>Doe</i>');

  await page.reload();
  await expect(page.getByLabel('Full name')).toHaveValue('Jane <i>Doe</i>');
  await expect(page.getByRole('radio', { name: 'ATS' })).toHaveAttribute('aria-checked', 'true');
  await expect.poll(() => previewText(page)).toContain('Jane <i>Doe</i>');
});

test('fit to one page shrinks a two-page CV', async ({ page }) => {
  await chooseFromMore(page, 'Load example');
  await page.getByRole('radio', { name: 'Awesome' }).click();
  const sheets = page.locator('iframe.preview-frame').first().contentFrame().locator('.sheet');
  await expect(sheets).toHaveCount(2);

  await page.getByRole('button', { name: 'Colour, font and pages' }).click();
  await page.getByLabel('Fit to pages').selectOption('1');

  await expect(page.getByRole('status').filter({ hasText: 'A4' })).toContainText('scaled to');
  await expect(sheets).toHaveCount(1);
});

test('exported JSON can be imported again', async ({ page }) => {
  await page.getByLabel('Full name').fill('Round Trip');
  const download = page.waitForEvent('download');
  await chooseFromMore(page, 'Export JSON');
  const file = await (await download).path();
  const exported = JSON.parse(await readFile(file, 'utf8')) as {
    schemaVersion: number;
    personal: { fullName: string };
  };
  expect(exported.schemaVersion).toBe(1);
  expect(exported.personal.fullName).toBe('Round Trip');

  await chooseFromMore(page, 'Clear all fields');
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

test('Download PDF on a narrow screen shows the preview and prints it', async ({ page }) => {
  // The preview iframe is created after the click, so print() is recorded through contentWindow.
  await page.addInitScript(() => {
    const record = window as Window & { printed?: string[] };
    record.printed = [];
    const original = Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, 'contentWindow');
    Object.defineProperty(HTMLIFrameElement.prototype, 'contentWindow', {
      get(this: HTMLIFrameElement) {
        const win = original?.get?.call(this) as Window | null;
        if (!win) {
          return win;
        }

        return new Proxy(win, {
          get(target, key) {
            if (key === 'print') {
              return () => record.printed?.push(target.document.title);
            }

            const value: unknown = Reflect.get(target, key);
            return typeof value === 'function' ? (value as () => unknown).bind(target) : value;
          },
        });
      },
    });
  });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.reload();
  await page.getByLabel('Full name').fill('Small Screen');
  await expect(page.locator('iframe.preview-frame')).toHaveCount(0);

  await page.getByRole('button', { name: 'Download PDF' }).click();

  await expect(page.locator('iframe.preview-frame').first()).toBeVisible();
  await expect
    .poll(() => page.evaluate(() => (window as Window & { printed?: string[] }).printed))
    .toEqual(['Small_Screen_CV']);
});

test('the first field is in view, and the menu and the save dialog are accessible', async ({
  page,
}) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await expect(page.getByLabel('Full name')).toBeInViewport({ ratio: 1 });

  const audit = async () => {
    const results = await new AxeBuilder({ page }).exclude('iframe').analyze();
    expect(results.violations.map((v) => v.id)).toEqual([]);
  };
  await page.getByRole('button', { name: 'More' }).click();
  await expect(page.getByRole('menu')).toBeVisible();
  await audit();
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Save the CV' })).toBeVisible();
  await audit();
});

test('on a phone the More menu stays on the screen', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 });
  await page.getByRole('button', { name: 'More' }).click();
  for (const item of await page.getByRole('menuitem').all()) {
    await expect(item).toBeInViewport({ ratio: 1 });
  }
});

test('preview frames are named for assistive technology', async ({ page }) => {
  // The CV pages inside the frames are print documents and are excluded from the audit above, but the
  // frames themselves must still have accessible names.
  const frames = page.locator('iframe');
  await expect(frames).toHaveCount(2);

  await expect(frames.nth(0)).toHaveAccessibleName('Your CV');
  // The filled-in example is decorative: hidden from assistive technology and out of the tab order.
  await expect(frames.nth(1)).toHaveAttribute('aria-hidden', 'true');
  await expect(frames.nth(1)).toHaveAttribute('tabindex', '-1');
  await expect(frames.nth(1)).toHaveAttribute('title', /^Example/);
});
