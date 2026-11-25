import { defineConfig, devices } from '@playwright/test';

const port = String(5199);

/**
 * Browser tests. Locally the installed Chrome is used (no browser download); in CI set
 * PLAYWRIGHT_CHANNEL=chromium after `playwright install chromium`.
 *
 * E2E_API_URL (e.g. http://localhost:5080) points the dev server's /api proxy at a running API and
 * enables the signed-in tests in e2e/account.spec.ts.
 */
export default defineConfig({
  testDir: './e2e',
  snapshotPathTemplate: '{testDir}/__screenshots__/{arg}{ext}',
  fullyParallel: true,
  // Cap parallel browsers against one local API and one Vite dev server so slow-machine contention
  // does not push tests past the 30 s timeout.
  workers: 4,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  expect: {
    toHaveScreenshot: { maxDiffPixelRatio: 0.02, animations: 'disabled' },
  },
  use: {
    ...devices['Desktop Chrome'],
    channel: process.env.PLAYWRIGHT_CHANNEL ?? 'chrome',
    baseURL: `http://localhost:${port}`,
    viewport: { width: 1800, height: 1300 },
    trace: 'retain-on-failure',
  },
  webServer: {
    command: `pnpm exec vite --port ${port} --strictPort`,
    url: `http://localhost:${port}/render.html`,
    reuseExistingServer: !process.env.CI,
    timeout: 120_000,
    env: {
      ...(process.env as Record<string, string>),
      ...(process.env.E2E_API_URL ? { services__api__http__0: process.env.E2E_API_URL } : {}),
    },
  },
});
