import { defineConfig } from '@playwright/test';

/**
 * E2E tests with the built extension loaded in Chromium (Playwright's bundled browser: branded Chrome
 * no longer loads unpacked extensions from the command line). Portal pages are served from the
 * adapters' synthetic fixtures through request interception, and the API is a local mock, so no test
 * contacts a portal or a real API. Where the bundled browser cannot start, the installed Edge is used. Install the browser once with `pnpm exec playwright install chromium`.
 */
export default defineConfig({
  testDir: './e2e',
  globalSetup: './e2e/global-setup.ts',
  // One mock API port and one browser profile per test: run the tests one after another.
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  use: { trace: 'retain-on-failure' },
});
