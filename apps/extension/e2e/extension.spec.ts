import type { Page } from '@playwright/test';
import { expect, portalPage, test } from './fixtures';

const JUSTJOINIT =
  'https://justjoin.it/job-offer/acme-software-senior-net-developer-krakow-net?utm_source=newsletter';
const JUSTJOINIT_NORMALIZED =
  'https://justjoin.it/job-offer/acme-software-senior-net-developer-krakow-net';
const LINKEDIN_SEARCH =
  'https://www.linkedin.com/jobs/search/?currentJobId=4098765432&keywords=dotnet&origin=JOBS_HOME';

/** Serves a fixture for every page of a portal host; nothing reaches the real portal. */
async function servePortal(page: Page, host: string, routes: Record<string, string>) {
  await page.context().route(`https://${host}/**`, async (route) => {
    const { pathname } = new URL(route.request().url());
    const fixture = routes[pathname] ?? routes['*'];
    await (fixture
      ? route.fulfill({ contentType: 'text/html; charset=utf-8', body: portalPage(fixture) })
      : route.fulfill({ status: 404, body: 'Not found' }));
  });
}

const saveButton = (page: Page) => page.getByRole('button', { name: 'Save to JustMakeAwsomeCv' });

test('saves an offer from the page through the side panel form', async ({
  page,
  api,
  signIn,
  openPanel,
}) => {
  await signIn();
  await servePortal(page, 'justjoin.it', { '*': 'justjoinit/offer-hybrid-salary.html' });
  await page.goto(JUSTJOINIT);

  await saveButton(page).click();
  const panel = await openPanel();

  await expect(panel.getByLabel('Job title')).toHaveValue('Senior .NET Developer');
  await expect(panel.getByLabel('Company')).toHaveValue('Acme Software');
  await expect(panel.getByLabel('From')).toHaveValue('18000');
  await panel.getByLabel('Stage').selectOption('Applied');
  await panel.getByRole('button', { name: 'Save' }).click();
  await expect(panel.getByRole('status')).toContainText('Saved.');

  const create = api.requests.find(
    (request) => request.method === 'POST' && request.path === '/api/v1/offers',
  );
  expect(create?.headers['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/);
  expect(create?.body).toMatchObject({
    source: 'Extension',
    url: JUSTJOINIT_NORMALIZED,
    title: 'Senior .NET Developer',
    company: 'Acme Software',
    stage: 'Applied',
    salaryMin: 18000,
    salaryMax: 24000,
  });
  // The page's button shows the saved offer.
  await expect(page.getByRole('button', { name: /✓ Saved · Applied/ })).toBeVisible();
});

test('asks to sign in before saving', async ({ page }) => {
  await servePortal(page, 'justjoin.it', { '*': 'justjoinit/offer-hybrid-salary.html' });
  await page.goto(JUSTJOINIT);

  await expect(page.getByRole('button', { name: 'Sign in to save' })).toBeVisible();
});

test('recognizes a saved LinkedIn job from search without any request to LinkedIn', async ({
  page,
  api,
  hosts,
  signIn,
}) => {
  api.seed('https://www.linkedin.com/jobs/view/4098765432/', {
    title: '.NET Developer',
    company: 'Initech',
    stage: 'TechnicalInterview',
    appliedAt: '2026-10-12T09:00:00.000Z',
  });
  await signIn();
  await servePortal(page, 'www.linkedin.com', {
    '/jobs/search/': 'linkedin/search-signed-in.html',
  });

  await page.goto(LINKEDIN_SEARCH);

  await expect(
    page.getByRole('button', { name: '✓ Saved · Technical interview · 12/10/2026' }),
  ).toBeVisible();
  const check = api.requests.find((request) => request.path === '/api/v1/offers/duplicates');
  expect(check?.query.get('url')).toBe('https://linkedin.com/jobs/view/4098765432');
  // Only the page the user opened (served from the fixture): no other request to LinkedIn.
  expect(hosts.get('www.linkedin.com')).toBe(1);
});

test('follows single-page navigation between offers and other pages', async ({ page, signIn }) => {
  await signIn();
  await servePortal(page, 'justjoin.it', {
    '/job-offer/acme-software-senior-net-developer-krakow-net':
      'justjoinit/offer-hybrid-salary.html',
    '*': 'justjoinit/offer-remote-undisclosed.html',
  });
  await page.goto(JUSTJOINIT);
  await expect(saveButton(page)).toBeVisible();

  // The portal renders a list without reloading the page.
  await page.evaluate(() => {
    history.pushState({}, '', '/job-offers/all-locations');
    document.querySelector('h1')?.remove();
  });
  await expect(saveButton(page)).toHaveCount(0);

  await page.evaluate((html) => {
    history.pushState({}, '', '/job-offer/initech-python-developer-remote');
    document.body.insertAdjacentHTML('afterbegin', html);
  }, '<main><h1>Python Developer</h1></main>');
  await expect(saveButton(page)).toBeVisible();
});

test('keeps an offer while the server is unavailable and sends it later', async ({
  page,
  context,
  extensionId,
  serviceWorker,
  api,
  signIn,
  openPanel,
}) => {
  await signIn();
  await servePortal(page, 'justjoin.it', { '*': 'justjoinit/offer-hybrid-salary.html' });
  await page.goto(JUSTJOINIT);
  api.unavailable = 503;

  await saveButton(page).click();
  const panel = await openPanel();
  await panel.getByRole('button', { name: 'Save' }).click();
  await expect(panel.getByRole('status')).toContainText('The server cannot be reached.');
  expect(await serviceWorker.evaluate(() => chrome.action.getBadgeText({}))).toBe('1');

  api.unavailable = null;
  const popup = await context.newPage();
  await popup.goto(`chrome-extension://${extensionId}/popup.html`);
  await popup.getByRole('button', { name: 'Send now' }).click();

  await expect(popup.getByRole('link', { name: 'Senior .NET Developer' })).toBeVisible();
  expect(api.offers).toHaveLength(1);
  const keys = api.requests
    .filter((request) => request.method === 'POST' && request.path === '/api/v1/offers')
    .map((request) => request.headers['idempotency-key']);
  expect(new Set(keys).size).toBe(1);
  expect(await serviceWorker.evaluate(() => chrome.action.getBadgeText({}))).toBe('');
});

test('has no accessibility violations in the popup, side panel and settings', async ({
  page,
  context,
  extensionId,
  signIn,
  openPanel,
}) => {
  const { AxeBuilder } = await import('@axe-core/playwright');
  const check = async (target: Page) => {
    const results = await new AxeBuilder({ page: target }).analyze();
    expect(results.violations.map((violation) => violation.id)).toEqual([]);
  };

  const signedOut = await context.newPage();
  await signedOut.goto(`chrome-extension://${extensionId}/popup.html`);
  await signedOut.getByLabel('E-mail').waitFor();
  await check(signedOut);

  await signIn();
  await servePortal(page, 'justjoin.it', { '*': 'justjoinit/offer-hybrid-salary.html' });
  await page.goto(JUSTJOINIT);
  await saveButton(page).click();
  const panel = await openPanel();
  await panel.getByLabel('Job title').waitFor();
  await check(panel);

  const options = await context.newPage();
  await options.goto(`chrome-extension://${extensionId}/options.html`);
  await options.getByLabel('Language', { exact: true }).waitFor();
  await check(options);
});
