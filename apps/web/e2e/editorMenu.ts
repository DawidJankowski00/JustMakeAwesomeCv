import type { Page } from '@playwright/test';

/** Chooses a tool of the CV creator from its More menu (in English). */
export async function chooseFromMore(page: Page, name: string | RegExp): Promise<void> {
  await page.getByRole('button', { name: 'More' }).click();
  await page.getByRole('menuitem', { name }).click();
}
