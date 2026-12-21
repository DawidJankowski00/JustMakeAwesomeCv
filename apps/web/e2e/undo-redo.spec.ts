import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

test('Ctrl+Z and Ctrl+Y in a text field of the guest CV follow the steps of the form', async ({
  page,
}) => {
  await page.goto('/editor');
  const name = page.getByLabel('Full name');
  const summary = page.getByRole('textbox', { name: 'Profile summary' });
  await name.pressSequentially('Ada');
  await summary.pressSequentially('Engineer');

  await page.keyboard.press('Control+z');
  await expect(summary).toHaveValue('');
  await expect(name).toHaveValue('Ada');
  // The focus is still in the summary, whose browser history knows nothing about the name.
  await page.keyboard.press('Control+z');
  await expect(name).toHaveValue('');
  await page.keyboard.press('Control+y');
  await page.keyboard.press('Control+y');
  await expect(name).toHaveValue('Ada');
  await expect(summary).toHaveValue('Engineer');
});

test('three changes made through the API are undone one by one and one is made again', async ({
  page,
  request,
}) => {
  // Runs against the real API (Development environment, SQLite and local storage).
  test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

  const email = `undo-${String(Date.now())}@example.com`;
  await page.goto('/cvs');
  await page.getByLabel('E-mail').fill(email);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'My CVs' })).toBeVisible();
  await page.getByRole('button', { name: 'New CV' }).click();
  await expect(page.getByRole('textbox', { name: 'CV name' })).toHaveValue('Untitled CV');
  const undo = page.getByRole('button', { name: 'Undo', exact: true });
  const redo = page.getByRole('button', { name: 'Redo', exact: true });
  await expect(undo).toBeDisabled();
  await expect(redo).toBeDisabled();

  const apiBase = process.env.E2E_API_URL ?? '';
  const login = await request.post(`${apiBase}/api/v1/dev/token`, { data: { email, name: null } });
  const { accessToken } = (await login.json()) as { accessToken: string };
  const url = `${apiBase}/api/v1/cvs/${new URL(page.url()).pathname.split('/').pop() ?? ''}`;
  const headers = { Authorization: `Bearer ${accessToken}` };
  const change = async (patch: Record<string, unknown>) => {
    const current = await request.get(url, { headers });
    const cv = (await current.json()) as { name: string; content: Record<string, unknown> };
    const saved = await request.put(url, {
      headers: {
        ...headers,
        'Idempotency-Key': crypto.randomUUID(),
        'If-Match': current.headers().etag ?? '',
      },
      data: { name: cv.name, content: { ...cv.content, ...patch }, changeNote: null },
    });
    expect(saved.ok()).toBe(true);
  };
  await change({ summary: 'First' });
  await change({ summary: 'Second' });
  await change({ interests: 'Chess' });

  const summary = page.getByRole('textbox', { name: 'Profile summary' });
  await expect(undo).toHaveAccessibleDescription(/^Undo: Interests/);
  await expect(summary).toHaveValue('Second');

  await undo.click();
  await expect(undo).toHaveAccessibleDescription(/^Undo: Summary/);
  await expect(page.getByText(/^Undone: Interests/)).toBeVisible();
  await expect(summary).toHaveValue('Second');
  await undo.click();
  await expect(summary).toHaveValue('First');
  await undo.click();
  await expect(summary).toHaveValue('');
  await expect(undo).toBeDisabled();

  await expect(redo).toHaveAccessibleDescription(/^Redo: Summary/);
  await redo.click();
  await expect(summary).toHaveValue('First');
  await expect(redo).toBeEnabled();

  const results = await new AxeBuilder({ page }).include('.topbar').analyze();
  expect(results.violations.map((v) => v.id)).toEqual([]);
  await page.setViewportSize({ width: 375, height: 812 });
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
  await page.screenshot({ path: 'test-results/undo-375.png' });
  await page.setViewportSize({ width: 1366, height: 800 });
  await page.screenshot({ path: 'test-results/undo-1366.png' });
});
