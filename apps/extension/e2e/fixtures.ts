import {
  chromium,
  expect,
  test as base,
  type BrowserContext,
  type Page,
  type Worker,
} from '@playwright/test';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { MockApi } from './mockApi';

const here = path.dirname(fileURLToPath(import.meta.url));
const extensionPath = path.resolve(here, '../.output/chrome-mv3');
const fixtures = path.resolve(here, '../../../packages/job-adapters/fixtures');

/** A synthetic portal page (see packages/job-adapters/fixtures). */
export const portalPage = (name: string) => readFileSync(path.join(fixtures, name), 'utf8');

interface Fixtures {
  context: BrowserContext;
  serviceWorker: Worker;
  extensionId: string;
  api: MockApi;
  /** Requests the browser made to each host (portal pages are served locally, never fetched). */
  hosts: Map<string, number>;
  /** Signs in through the popup with the development sign-in of the mock API. */
  signIn: () => Promise<void>;
  /** Opens the side panel page of the tab the user saved from, as the browser does. */
  openPanel: () => Promise<Page>;
}

const launch = (browser: { channel: string } | { executablePath: string }) =>
  chromium.launchPersistentContext('', {
    ...browser,
    args: [`--disable-extensions-except=${extensionPath}`, `--load-extension=${extensionPath}`],
  });

let useEdge = false;

/**
 * CHROMIUM_PATH: the Chromium build to use, with no other tried. Without it, Playwright's own, or the installed
 * Edge (it still loads unpacked extensions from the command line) where Playwright's cannot start.
 */
async function launchWithExtension(): Promise<BrowserContext> {
  if (process.env.CHROMIUM_PATH) {
    return launch({ executablePath: process.env.CHROMIUM_PATH });
  }

  if (useEdge) {
    return launch({ channel: 'msedge' });
  }

  try {
    return await launch({ channel: 'chromium' });
  } catch (error) {
    const context = await launch({ channel: 'msedge' }).catch(() => {
      // Playwright's own message says what to do.
      throw error;
    });
    useEdge = true;
    console.warn("Playwright's Chromium cannot start here: the tests run in the installed Edge.");
    return context;
  }
}

export const test = base.extend<Fixtures>({
  // eslint-disable-next-line no-empty-pattern
  context: async ({}, use) => {
    const context = await launchWithExtension();
    await use(context);
    await context.close();
  },
  serviceWorker: async ({ context }, use) => {
    const worker = context.serviceWorkers()[0] ?? (await context.waitForEvent('serviceworker'));
    await use(worker);
  },
  extensionId: async ({ serviceWorker }, use) => {
    await use(new URL(serviceWorker.url()).host);
  },
  // eslint-disable-next-line no-empty-pattern
  api: async ({}, use) => {
    const api = new MockApi();
    await api.start();
    await use(api);
    await api.stop();
  },
  hosts: async ({ context }, use) => {
    const hosts = new Map<string, number>();
    context.on('request', (request) => {
      const { host } = new URL(request.url());
      hosts.set(host, (hosts.get(host) ?? 0) + 1);
    });
    await use(hosts);
  },
  // Depends on `api`: the development sign-in is served by the mock API.
  signIn: async ({ context, extensionId, api }, use) => {
    await use(async () => {
      const popup = await context.newPage();
      await popup.goto(`chrome-extension://${extensionId}/popup.html`);
      await popup.getByLabel('E-mail').fill('ada@example.com');
      await popup.getByRole('button', { name: 'Sign in' }).click();
      await popup.getByText('Signed in as ada@example.com').waitFor();
      await popup.close();
      expect(api.requests.some((request) => request.path === '/api/v1/dev/token')).toBe(true);
    });
  },
  openPanel: async ({ context, extensionId, serviceWorker }, use) => {
    await use(async () => {
      // The tab whose draft the click stored (the extension knows tabs by ID only).
      let tabId: number | null = null;
      await expect
        .poll(async () => {
          tabId = await serviceWorker.evaluate(async () => {
            const stored = await chrome.storage.session.get(null);
            const ids = Object.keys(stored)
              .filter((key) => key.startsWith('draft.'))
              .map((key) => Number(key.slice('draft.'.length)));
            return ids.at(-1) ?? null;
          });
          return tabId;
        })
        .not.toBeNull();
      const panel = await context.newPage();
      await panel.goto(`chrome-extension://${extensionId}/sidepanel.html?tab=${String(tabId)}`);
      return panel;
    });
  },
});

export { expect };
