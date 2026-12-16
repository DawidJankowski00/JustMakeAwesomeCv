import { chromium, expect, test, type BrowserContext } from '@playwright/test';
import { execSync } from 'node:child_process';
import { cpSync, mkdtempSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const built = path.join(root, '.output', 'chrome-mv3-local-edition');

interface Chrome {
  runtime: { getManifest: () => { version: string } };
  storage: {
    local: {
      set: (items: Record<string, unknown>) => Promise<void>;
      get: (key: string) => Promise<Record<string, unknown>>;
    };
  };
  alarms: { create: (name: string, info: { when: number }) => Promise<void> };
}

function build(version: string, folder: string) {
  execSync('pnpm exec wxt build --mode local-edition', {
    cwd: root,
    stdio: 'inherit',
    env: { ...process.env, JMAC_AUTH: 'local', JMAC_VERSION: version },
  });
  rmSync(folder, { recursive: true, force: true });
  cpSync(built, folder, { recursive: true });
}

async function serviceWorker(context: BrowserContext) {
  return context.serviceWorkers()[0] ?? (await context.waitForEvent('serviceworker'));
}

test('an open browser switches to the new extension in the same folder and stays paired', async () => {
  test.setTimeout(180_000);
  const temp = mkdtempSync(path.join(tmpdir(), 'jmac-ext-reload-'));
  const folder = path.join(temp, 'extension');
  const next = path.join(temp, 'next');
  build('9.0.1', next);
  build('9.0.0', folder);

  let installed = '9.0.0';
  const api = createServer((_request, response) => {
    response.setHeader('Access-Control-Allow-Origin', '*');
    response.setHeader('Access-Control-Allow-Headers', 'Authorization');
    response.setHeader('Content-Type', 'application/json');
    response.end(JSON.stringify({ version: installed }));
  });
  await new Promise<void>((resolve) => api.listen(0, '127.0.0.1', resolve));
  const { port } = api.address() as AddressInfo;

  const context = await chromium.launchPersistentContext(path.join(temp, 'profile'), {
    channel: process.env.PLAYWRIGHT_CHANNEL ?? 'msedge',
    headless: false,
    args: ['--headless=new', `--disable-extensions-except=${folder}`, `--load-extension=${folder}`],
  });
  try {
    const worker = await serviceWorker(context);
    await worker.evaluate(async (localPort) => {
      const { chrome } = globalThis as unknown as { chrome: Chrome };
      await chrome.storage.local.set({
        settings: { localPort },
        'auth.localSession': { accessToken: 'paired', expiresAt: Date.now() + 86_400_000 },
      });
    }, port);

    // The app update: new files in the same folder, then the API names the new version.
    cpSync(next, folder, { recursive: true });
    installed = '9.0.1';
    const reloaded = context.waitForEvent('serviceworker', { timeout: 60_000 });
    await worker.evaluate(async () => {
      const { chrome } = globalThis as unknown as { chrome: Chrome };
      await chrome.alarms.create('new-version', { when: Date.now() + 100 });
    });

    const after = await (
      await reloaded
    ).evaluate(async () => {
      const { chrome } = globalThis as unknown as { chrome: Chrome };
      const stored = await chrome.storage.local.get('auth.localSession');
      return {
        version: chrome.runtime.getManifest().version,
        paired: 'auth.localSession' in stored,
      };
    });
    expect(after).toEqual({ version: '9.0.1', paired: true });
  } finally {
    await context.close();
    await new Promise((resolve) => api.close(resolve));
    rmSync(temp, { recursive: true, force: true });
  }
});
