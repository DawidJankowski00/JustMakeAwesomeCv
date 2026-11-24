import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

// The local edition's web app as the API serves it on this computer (`dotnet publish -p:IncludeWebApp=true`, then
// the published API): same origin as the API, its own content security policy, a working service worker.
const localUrl = process.env.E2E_LOCAL_EDITION_URL ?? '';
const localSecret = process.env.E2E_LOCAL_CLIENT_SECRET ?? '';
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

test('local ticket signs in to the offers list, rejects reuse and passes accessibility checks', async ({
  browser,
  request,
}) => {
  test.skip(
    !localSecret,
    'Needs E2E_LOCAL_CLIENT_SECRET (base64 local-client.key secret) to mint a one-time ticket.',
  );

  const tokenRes = await request.post(`${localUrl}/api/v1/local/token`, {
    data: { secret: localSecret },
  });
  expect(tokenRes.ok()).toBe(true);
  const { accessToken: ownerToken } = (await tokenRes.json()) as { accessToken: string };

  const ticketRes = await request.post(`${localUrl}/api/v1/local/tickets`, {
    headers: { Authorization: `Bearer ${ownerToken}` },
    data: { name: 'Playwright E2E' },
  });
  expect(ticketRes.ok()).toBe(true);
  const { ticket } = (await ticketRes.json()) as { ticket: string };

  // 1. Fresh browser context opens /signin?redirect=/offers#ticket=... → signed in on /offers, hash stripped.
  const signedInContext = await browser.newContext();
  const page = await signedInContext.newPage();
  await page.goto(`${localUrl}/signin?redirect=%2Foffers#ticket=${encodeURIComponent(ticket)}`);
  await expect(page).toHaveURL(
    new RegExp(`${localUrl.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}/offers$`),
  );
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  expect(new URL(page.url()).hash).toBe('');
  await signedInContext.close();

  // 2. Reusing the same ticket in a fresh context is rejected and shows the accessible desktop-app prompt.
  const reusedContext = await browser.newContext();
  const reusedPage = await reusedContext.newPage();
  await reusedPage.goto(
    `${localUrl}/signin?redirect=%2Foffers#ticket=${encodeURIComponent(ticket)}`,
  );
  await expect(reusedPage.getByRole('alert')).toBeVisible();
  await expect(reusedPage.locator('input')).toHaveCount(0);
  expect(new URL(reusedPage.url()).hash).toBe('');

  const a11y = await new AxeBuilder({ page: reusedPage }).analyze();
  expect(a11y.violations).toEqual([]);
  await reusedContext.close();
});
