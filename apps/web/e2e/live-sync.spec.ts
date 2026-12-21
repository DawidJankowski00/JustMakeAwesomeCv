import { expect, test } from '@playwright/test';

// Runs against the real API (Development environment, SQLite and local storage).
test.skip(!process.env.E2E_API_URL, 'Needs the API: set E2E_API_URL to its address.');

const uniqueEmail = (prefix: string) =>
  `${prefix}-${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}@example.com`;

test('an open CV shows a change saved by a second client within 3 seconds', async ({
  page,
  request,
}) => {
  await page.goto('/cvs');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  const email = uniqueEmail('livesync');
  await page.getByLabel('E-mail').fill(email);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'My CVs' })).toBeVisible();

  await page.getByRole('button', { name: 'New CV' }).click();
  await expect(page.getByRole('textbox', { name: 'CV name' })).toHaveValue('Untitled CV');
  await page.getByLabel('Full name').fill('Ada Lovelace');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved as version 2.')).toBeVisible();

  // Extract CV id and the signed-in user's token from the browser session to act as a second client.
  const cvId = new URL(page.url()).pathname.split('/').pop() ?? '';
  expect(cvId).toBeTruthy();

  // Second client signs in as the same user through the dev token endpoint and saves a new version.
  const apiBase = process.env.E2E_API_URL ?? '';
  const login = await request.post(`${apiBase}/api/v1/dev/token`, {
    data: { email, name: null },
  });
  expect(login.ok()).toBe(true);
  const { accessToken } = (await login.json()) as { accessToken: string };
  const authHeader = `Bearer ${accessToken}`;

  // Second client reads the current CV and saves a new version.
  const current = await request.get(`${apiBase}/api/v1/cvs/${cvId}`, {
    headers: { Authorization: authHeader },
  });
  expect(current.ok()).toBe(true);
  const etag = current.headers().etag;
  const currentCv = (await current.json()) as {
    name: string;
    content: Record<string, unknown>;
  };

  const updatedContent = {
    ...currentCv.content,
    summary: 'Updated from another client',
  };

  const startedAt = Date.now();
  const put = await request.put(`${apiBase}/api/v1/cvs/${cvId}`, {
    headers: {
      Authorization: authHeader,
      'Idempotency-Key': crypto.randomUUID(),
      ...(etag ? { 'If-Match': etag } : {}),
    },
    data: {
      name: currentCv.name,
      content: updatedContent,
      changeNote: 'Second client edit',
    },
  });
  expect(put.ok()).toBe(true);

  // The open page picks up the change within 3 seconds without a reload.
  await expect(page.getByRole('textbox', { name: 'Profile summary' })).toHaveValue(
    'Updated from another client',
    {
      timeout: 3_000,
    },
  );
  expect(Date.now() - startedAt).toBeLessThan(3_000);
  await expect(page.getByText(/Updated from elsewhere:.*Summary/i)).toBeVisible();
});
