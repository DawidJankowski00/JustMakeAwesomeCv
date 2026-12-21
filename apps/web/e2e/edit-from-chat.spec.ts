import { randomUUID } from 'node:crypto';
import { expect, test } from '@playwright/test';
import { PublishedApp } from './publishedApp';

/** The folder with the published `api` and `mcp`: `artifacts/publish` after `desktop-release.ps1`. */
const published = process.env.E2E_PUBLISHED_APP ?? '';
test.skip(!published, 'Needs the published API and MCP server: set E2E_PUBLISHED_APP.');

/** How soon an open CV shows a change, counted from the answer the client got. */
const TARGET_MS = 3_000;

interface EditAnswer {
  cv: { id: string; versionNo: number };
  changes: { place: string; before: unknown; after: unknown }[];
  address: string;
  canUndo: boolean;
}

let app: PublishedApp;
test.beforeAll(async () => {
  app = await PublishedApp.start(published);
});
test.afterAll(async () => {
  // Not there when the start failed.
  await (app as PublishedApp | undefined)?.stop();
});

test('main PL is edited from the chat, shown in the open creator and undone from both places', async ({
  page,
  request,
}, info) => {
  test.setTimeout(90_000);

  const post = async <T>(address: string, data: unknown, token?: string): Promise<T> => {
    const answer = await request.post(`${app.url}/api/v1${address}`, {
      data,
      headers: {
        'Idempotency-Key': randomUUID(),
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
    });
    expect(answer.ok(), `${address}: ${String(answer.status())}`).toBe(true);
    return (await answer.json()) as T;
  };
  const { accessToken } = await post<{ accessToken: string }>('/local/token', {
    secret: app.clientSecret(),
  });
  const cv = await post<{ id: string }>(
    '/cvs',
    {
      name: 'Moje CV',
      isMaster: true,
      content: {
        settings: { template: 'awesome', lang: 'pl' },
        summary: 'Programista z doświadczeniem w Javie.',
        experience: [
          { company: 'Contoso', role: 'Programista', start: '2020', description: 'Budowa API' },
          { company: 'Fabrikam', role: 'Tester', start: '2018', description: 'Testy' },
        ],
      },
    },
    accessToken,
  );
  const { ticket } = await post<{ ticket: string }>(
    '/local/tickets',
    { name: 'Playwright' },
    accessToken,
  );

  await page.goto(
    `${app.url}/signin?redirect=${encodeURIComponent(`/editor/${cv.id}`)}#ticket=${encodeURIComponent(ticket)}`,
  );
  const summary = page.locator(
    '[data-cv-field="summary"] textarea, textarea[data-cv-field="summary"]',
  );
  const role = page.locator(
    '[data-cv-field="experience.0.role"] input, input[data-cv-field="experience.0.role"]',
  );
  await expect(summary).toHaveValue('Programista z doświadczeniem w Javie.');
  await page.getByRole('button', { name: 'Zmiany' }).click();
  const panel = page.getByRole('complementary', { name: 'Zmiany' });
  await expect(panel).toBeVisible();

  const client = await app.connect();
  /** Waits for the page and says how long it took after the client had its answer. */
  const shown = async (what: string, answeredAt: number, check: () => Promise<void>) => {
    await check();
    const ms = Date.now() - answeredAt;
    info.annotations.push({ type: 'time to the page', description: `${what}: ${String(ms)} ms` });
    console.log(`${what}: on the page ${String(ms)} ms after the answer`);
    expect(ms, what).toBeLessThan(TARGET_MS);
  };

  // The user: "In the summary of main PL change Javie to C#."
  const first = await client.call<EditAnswer>('edit_cv', {
    cv: 'main PL',
    edits: [{ op: 'replaceText', place: 'summary', find: 'Javie', value: 'C#' }],
  });
  await shown('summary', Date.now(), () =>
    expect(summary).toHaveValue('Programista z doświadczeniem w C#.', { timeout: TARGET_MS }),
  );
  expect(first.cv.id).toBe(cv.id);
  expect(first.address).toBe(`${app.url}/editor/${cv.id}`);
  expect(first.changes).toEqual([
    expect.objectContaining({
      place: 'summary',
      before: 'Programista z doświadczeniem w Javie.',
      after: 'Programista z doświadczeniem w C#.',
    }),
  ]);

  // "In my job at Contoso write Starszy programista."
  await client.call<EditAnswer>('edit_cv', {
    cv: 'main PL',
    edits: [
      {
        op: 'set',
        place: 'experience[0].role',
        value: 'Starszy programista',
        expected: 'Programista',
      },
    ],
  });
  await shown('position', Date.now(), () =>
    expect(role).toHaveValue('Starszy programista', { timeout: TARGET_MS }),
  );

  // Both are in the panel, made by the assistant, with what was there and what is there now.
  const second = panel.getByRole('region', { name: 'Wersja 2' });
  await expect(second.getByText(/Asystent/)).toBeVisible();
  await expect(second.locator('del')).toContainText('Javie');
  await expect(second.locator('ins')).toContainText('C#');
  const third = panel.getByRole('region', { name: 'Wersja 3' });
  await expect(third.getByText(/Asystent/)).toBeVisible();
  await expect(third.locator('ins')).toContainText('Starszy');

  // The last change is undone on the page...
  const undo = page.getByRole('button', { name: 'Cofnij', exact: true });
  await expect(undo).toHaveAccessibleDescription(/^Cofnij: .*\(Asystent\)/);
  await undo.click();
  await expect(role).toHaveValue('Programista');
  await expect(summary).toHaveValue('Programista z doświadczeniem w C#.');

  // ...and the one before it from the chat: "undo".
  const undone = await client.call<EditAnswer>('undo_cv_change', { cv: 'main PL' });
  await shown('undo', Date.now(), () =>
    expect(summary).toHaveValue('Programista z doświadczeniem w Javie.', { timeout: TARGET_MS }),
  );
  expect(undone.canUndo).toBe(false);
  await expect(undo).toBeDisabled();

  // Both undone changes can be made again, from either place.
  await page.getByRole('button', { name: 'Ponów', exact: true }).click();
  await expect(summary).toHaveValue('Programista z doświadczeniem w C#.');
  await client.call<EditAnswer>('redo_cv_change', { cv: 'main PL' });
  await expect(role).toHaveValue('Starszy programista');
});
