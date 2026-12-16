import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

// Runs against the real API (SQLite and local storage): see README.
test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

test('a CV made for an offer is edited in the creator and its newest version is used', async ({
  page,
}) => {
  const suffix = `${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}`;
  const name = `Generated ${suffix}`;

  // The requests of the page carry the user's token: it is reused to save a CV as generated.
  let token = '';
  page.on('request', (request) => {
    token = request.headers().authorization ?? token;
  });
  await page.goto('/offers/new');
  await page.getByLabel('E-mail').fill(`offer-cvs-${suffix}@example.com`);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByLabel(/Position/).fill('Backend Developer');
  await page.getByLabel(/Company/).fill('Acme E2E');
  await page.getByRole('button', { name: 'Save offer' }).click();
  await expect(page.getByRole('heading', { name: 'Backend Developer' })).toBeVisible();
  const offerId = new URL(page.url()).pathname.split('/').at(-1);
  const created = await page.request.post('/api/v1/cvs', {
    headers: { Authorization: token },
    data: {
      name,
      author: 'Ai',
      sourceOfferId: offerId,
      content: {
        settings: { template: 'ats', lang: 'en' },
        personal: { fullName: 'Ada Generated' },
        summary: 'x',
        experience: [],
      },
    },
  });
  expect(created.status()).toBe(201);

  await page.reload();
  const card = page.getByRole('region', { name: 'CV for this offer' });
  await card.getByRole('button', { name: `Use for this offer: ${name}` }).click();
  await expect(card.getByText(`${name} v1`, { exact: true })).toBeVisible();

  await card.getByRole('link', { name: `Edit: ${name}` }).click();
  await page.getByLabel('Full name').fill('Ada Edited');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 2.')).toBeVisible();
  await page.getByRole('link', { name: /To the offer/ }).click();

  await expect(
    card.getByText('This offer uses version 1 of the CV. The newest is version 2.'),
  ).toBeVisible();
  const results = await new AxeBuilder({ page }).include('main').analyze();
  expect(
    results.violations
      .filter((v) => v.impact === 'serious' || v.impact === 'critical')
      .map((v) => v.id),
  ).toEqual([]);
  await card.getByRole('button', { name: 'Use version 2' }).click();
  await expect(card.getByText(`${name} v2`, { exact: true })).toBeVisible();
});
