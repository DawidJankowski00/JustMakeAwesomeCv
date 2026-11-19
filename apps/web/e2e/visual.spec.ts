import { pathToFileURL } from 'node:url';
import path from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import {
  createTranslator,
  emptyState,
  listTemplates,
  loadSample,
  type Language,
} from '@jmac/cv-engine';

/**
 * Visual regression of the 41 CV templates in both languages (first page, sample CV).
 *
 * The reference screenshots were taken from the original CVMaker, so the port must look the same:
 *   CVMAKER_DIR=C:/dev/cv/CVMaker pnpm exec playwright test visual --update-snapshots
 * Without CVMAKER_DIR the tests render this app's /render.html and compare with those references.
 */
const cvmakerDir = process.env.CVMAKER_DIR;
const languages: Language[] = ['en', 'pl'];
const templateIds = listTemplates(createTranslator('en').t).map(({ id }) => id);

async function openOriginal(page: Page, template: string, lang: Language): Promise<void> {
  const { t } = createTranslator(lang);
  const base = emptyState(lang);
  base.settings.template = template;
  base.settings.showExample = false;
  const state = loadSample(base, t);

  await page.addInitScript((json: string) => {
    localStorage.setItem('cvmaker:v1', json);
  }, JSON.stringify(state));
  await page.goto(pathToFileURL(path.join(cvmakerDir ?? '', 'index.html')).href);
  await page.evaluate(() => document.fonts.ready);
  // CVMaker re-renders once web fonts are loaded; then its preview scaling is removed.
  await page.waitForTimeout(500);
  await page.evaluate(() => {
    const cv = document.getElementById('cv');
    if (cv) {
      cv.style.transform = 'none';
    }
  });
}

async function openPort(page: Page, template: string, lang: Language): Promise<void> {
  await page.goto(`/render.html?sample=${lang}&template=${template}`);
  await page.locator('body[data-ready="true"]').waitFor();
}

for (const lang of languages) {
  for (const template of templateIds) {
    test(`${template} (${lang}) looks like CVMaker`, async ({ page }) => {
      await (cvmakerDir ? openOriginal(page, template, lang) : openPort(page, template, lang));
      // Half size keeps the reference images small; layout differences remain clearly visible.
      await page.evaluate(() => {
        const cv = document.getElementById('cv');
        if (cv) {
          cv.style.zoom = '0.5';
        }
      });

      await expect(page.locator('#cv .sheet').first()).toHaveScreenshot(`${template}-${lang}.png`);
    });
  }
}
