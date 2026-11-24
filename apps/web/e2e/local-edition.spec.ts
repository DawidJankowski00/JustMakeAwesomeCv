import { expect, test } from '@playwright/test';

// The local edition's web app as the API serves it on this computer (`dotnet publish -p:IncludeWebApp=true`, then
// the published API): same origin as the API, its own content security policy, a working service worker.
const localUrl = process.env.E2E_LOCAL_EDITION_URL ?? '';
test.skip(
  !localUrl,
  'Needs the API serving the web app: set E2E_LOCAL_EDITION_URL, e.g. http://127.0.0.1:47820.',
);

test('the API serves the web app, which runs under its policy and installs its service worker', async ({
  page,
}) => {
  const blocked: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error' && message.text().includes('Content Security Policy')) {
      blocked.push(message.text());
    }
  });

  await page.goto(`${localUrl}/editor`);
  await expect(page.locator('#root')).not.toBeEmpty();
  expect(new URL(page.url()).hostname).toBe('127.0.0.1');

  const worker = await page.evaluate(async () => {
    const registration = await navigator.serviceWorker.ready;
    return registration.active?.scriptURL ?? null;
  });
  expect(worker).toBe(`${localUrl}/sw.js`);

  // A deep link opened directly is the web app too, not an API error.
  await page.goto(`${localUrl}/offers/00000000-0000-7000-8000-000000000000/tailor`);
  await expect(page.locator('#root')).not.toBeEmpty();

  expect(blocked).toEqual([]);
});
