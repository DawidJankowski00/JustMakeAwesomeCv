import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

// The pages a guest sees, at a desktop and a phone width: no accessibility violations at any impact (the CV pages inside
// the preview frames are print documents and are checked by the template tests), and nothing wider than a phone screen.
const widths = [
  { name: 'desktop', viewport: { width: 1800, height: 1300 } },
  { name: 'phone', viewport: { width: 375, height: 812 } },
] as const;

for (const { name, viewport } of widths) {
  for (const path of ['/', '/editor', '/signin']) {
    test(`${path} on a ${name} has no accessibility violations`, async ({ page }) => {
      await page.setViewportSize(viewport);
      await page.goto(path);
      await page.locator('main').waitFor();

      const results = await new AxeBuilder({ page }).exclude('iframe').analyze();

      expect(
        results.violations.map(
          (v) => `${v.impact ?? ''} ${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
        ),
      ).toEqual([]);
      if (name === 'phone') {
        const overflow = await page.evaluate(
          () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
        );
        expect(overflow).toBeLessThanOrEqual(0);
      }
    });
  }
}
