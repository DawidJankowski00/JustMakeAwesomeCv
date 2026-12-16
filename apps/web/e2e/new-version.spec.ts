import {
  cpSync,
  existsSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  renameSync,
  rmSync,
  writeFileSync,
} from 'node:fs';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';

// Serves the built app (pnpm build) from a folder that is replaced while a tab is open, as an update does.
const dist = fileURLToPath(new URL('../dist', import.meta.url));
test.skip(!existsSync(join(dist, 'index.html')), 'Needs the built app: run pnpm build.');

const TYPES: Record<string, string> = {
  '.html': 'text/html',
  '.js': 'text/javascript',
  '.css': 'text/css',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.webmanifest': 'application/manifest+json',
};

/**
 * The same app as the next build would have it: every script has a new name, and so has every place that loads it. A
 * script that changed under its old name would be taken from the stored app, which no real build does.
 */
function nextBuild(): string {
  const folder = mkdtempSync(join(tmpdir(), 'jmac-web-next-'));
  cpSync(dist, folder, { recursive: true });
  const assets = join(folder, 'assets');
  const scripts = new Map(
    readdirSync(assets)
      .filter((name) => name.endsWith('.js'))
      .map((name) => [name, name.replace('-', '-next-')]),
  );
  for (const path of readdirSync(folder, { recursive: true, encoding: 'utf8' })) {
    if (/\.(html|js)$/.test(path)) {
      const file = join(folder, path);
      let text = readFileSync(file, 'utf8');
      for (const [name, renamed] of scripts) {
        text = text.replaceAll(name, renamed);
      }

      writeFileSync(file, text.replace(/(url:"[^"]+\.html",revision:")[^"]+/g, '$1next'));
    }
  }

  for (const [name, renamed] of scripts) {
    renameSync(join(assets, name), join(assets, renamed));
  }

  return folder;
}

let server: Server;
let origin: string;
let root: string;
let next: string;

test.beforeEach(async () => {
  root = dist;
  next = nextBuild();
  server = createServer((request, response) => {
    const path = normalize(new URL(request.url ?? '/', 'http://localhost').pathname);
    const file = extname(path) ? join(root, path) : join(root, 'index.html');
    if (!file.startsWith(root) || !existsSync(file)) {
      response.writeHead(404).end();
      return;
    }

    response.writeHead(200, {
      'Content-Type': TYPES[extname(file)] ?? 'application/octet-stream',
      'Cache-Control': 'no-cache',
    });
    response.end(readFileSync(file));
  });
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve));
  origin = `http://127.0.0.1:${String((server.address() as AddressInfo).port)}`;
});

test.afterEach(() => {
  server.closeAllConnections();
  server.close();
  rmSync(next, { recursive: true, force: true });
});

const entry = (page: Page) =>
  page.locator('script[type="module"][src]').first().getAttribute('src');

/** Opens the page and waits until its service worker has stored the app. */
async function open(page: Page, path: string) {
  await page.goto(`${origin}${path}`);
  await page.evaluate(async () => {
    await navigator.serviceWorker.ready;
  });
  expect(await entry(page)).not.toContain('main-next-');
}

test('an untouched tab moves to the new version when it gets the focus', async ({ page }) => {
  await open(page, '/');
  root = next;
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));

  await expect.poll(() => entry(page), { timeout: 20_000 }).toContain('main-next-');
  await expect(page.getByText('A new version is ready.')).toHaveCount(0);
});

test('a CV being written is asked about the new version and survives the refresh', async ({
  page,
}) => {
  await open(page, '/editor');
  await page.getByRole('button', { name: 'EN', exact: true }).click();
  await page.getByLabel('Full name').fill('Update Person');
  root = next;
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));

  await page.getByRole('button', { name: 'Refresh', exact: true }).click();
  await expect.poll(() => entry(page), { timeout: 20_000 }).toContain('main-next-');
  await expect(page.getByLabel('Full name')).toHaveValue('Update Person');
});
