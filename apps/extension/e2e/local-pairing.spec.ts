import { chromium, expect, test } from '@playwright/test';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { portalPage } from './fixtures';

const here = path.dirname(fileURLToPath(import.meta.url));
const extensionDir = path.resolve(here, '..', '.output', 'chrome-mv3-local-edition');
const localUrl = process.env.E2E_LOCAL_EDITION_URL ?? '';
const localSecret = process.env.E2E_LOCAL_CLIENT_SECRET ?? '';

test.skip(
  !localUrl || !localSecret,
  'Needs a running Local API: set E2E_LOCAL_EDITION_URL and E2E_LOCAL_CLIENT_SECRET after `pnpm --filter @jmac/extension build:local`.',
);

test('local build manifest drops identity permission and pairs to save an offer against the real Local API', async ({
  request,
}) => {
  const manifest = JSON.parse(readFileSync(path.join(extensionDir, 'manifest.json'), 'utf8')) as {
    permissions?: string[];
    host_permissions?: string[];
  };
  expect(manifest.permissions).not.toContain('identity');
  expect(manifest.host_permissions).toContain('http://127.0.0.1/*');

  const apiOrigin = new URL(localUrl);
  const port = apiOrigin.port || '80';

  const tokenRes = await request.post(`${localUrl}/api/v1/local/token`, {
    data: { secret: localSecret },
  });
  expect(tokenRes.ok()).toBe(true);
  const { accessToken: ownerToken } = (await tokenRes.json()) as { accessToken: string };

  const codeRes = await request.post(`${localUrl}/api/v1/local/pairing-codes`, {
    headers: { Authorization: `Bearer ${ownerToken}` },
    data: { name: 'Playwright Local Extension' },
  });
  expect(codeRes.ok()).toBe(true);
  const { code } = (await codeRes.json()) as { code: string };

  const profileDir = mkdtempSync(path.join(tmpdir(), 'jmac-ext-local-e2e-'));
  const context = await chromium.launchPersistentContext(profileDir, {
    channel: process.env.PLAYWRIGHT_CHANNEL ?? 'msedge',
    headless: false,
    args: [
      '--headless=new',
      `--disable-extensions-except=${extensionDir}`,
      `--load-extension=${extensionDir}`,
    ],
  });

  try {
    let [worker] = context.serviceWorkers();
    worker ??= await context.waitForEvent('serviceworker', { timeout: 15_000 });
    const extensionId = new URL(worker.url()).host;

    // 1. Pair through the extension popup with the code and port.
    const popup = await context.newPage();
    await popup.goto(`chrome-extension://${extensionId}/popup.html`);
    await popup.getByLabel('Pairing code').fill(code);
    await popup.getByLabel('Local API port').fill(port);
    await popup.getByRole('button', { name: 'Connect' }).click();
    await expect(popup.getByRole('button', { name: 'Disconnect' })).toBeVisible();
    await popup.close();

    // 2. Open a fixture offer page, click Save and submit the side panel form.
    const offerPage = await context.newPage();
    await context.route('https://justjoin.it/**', (route) =>
      route.fulfill({
        contentType: 'text/html; charset=utf-8',
        body: portalPage('justjoinit/offer-hybrid-salary.html'),
      }),
    );
    await offerPage.goto(
      'https://justjoin.it/job-offer/acme-software-senior-net-developer-krakow-net',
    );
    await offerPage.getByRole('button', { name: 'Save to JustMakeAwsomeCv' }).click();

    const tabId = await worker.evaluate(async (): Promise<number> => {
      const api = (
        globalThis as unknown as {
          chrome: {
            storage: { session: { get: (keys: null) => Promise<Record<string, unknown>> } };
          };
        }
      ).chrome;
      const items = await api.storage.session.get(null);
      const key = Object.keys(items).find((k) => k.startsWith('draft.'));
      return key ? Number(key.slice('draft.'.length)) : 0;
    });
    expect(tabId).toBeGreaterThan(0);

    const panel = await context.newPage();
    await panel.goto(`chrome-extension://${extensionId}/sidepanel.html?tab=${String(tabId)}`);
    await expect(panel.getByLabel('Job title')).toHaveValue('Senior .NET Developer');
    await panel.getByRole('button', { name: 'Save' }).click();
    await expect(panel.getByRole('status')).toContainText('Saved.');

    // 3. Confirm the offer was persisted in the real Local API.
    const offersRes = await request.get(`${localUrl}/api/v1/offers`, {
      headers: { Authorization: `Bearer ${ownerToken}` },
    });
    expect(offersRes.ok()).toBe(true);
    const offersBody = (await offersRes.json()) as { items: { title: string; company: string }[] };
    expect(offersBody.items).toContainEqual(
      expect.objectContaining({ title: 'Senior .NET Developer', company: 'Acme Software' }),
    );
  } finally {
    await context.close();
    rmSync(profileDir, { recursive: true, force: true });
  }
});
