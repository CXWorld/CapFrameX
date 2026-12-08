import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { stubService } from './stub-service';

/**
 * The kit page (`/dev/kit`), which only a development build has: the `kit` project of
 * `playwright.config.ts` serves one.
 *
 * Every component of `ui/` is on it in its states, so this is where the kit is checked as a whole:
 * that each section is drawn, in every look and theme, and that axe finds nothing there.
 */

const SECTIONS = ['buttons', 'fields', 'choices', 'tabs', 'tiles', 'charts', 'records', 'settings', 'icons', 'menu', 'table', 'dialog'];

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path, fullPage: true });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('the kit', () => {
  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`every component in the ${desktop} look, ${theme}, and axe finds nothing`, async ({ page }, testInfo) => {
        await page.setViewportSize({ width: 1280, height: 800 });
        await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? 'system' : 'custom' }, theme });
        await page.goto('/dev/kit');

        await expect(page.locator('cx-page-header h1')).toHaveText('Kit');

        for (const section of SECTIONS) {
          await expect(page.locator(`cx-card[data-kit="${section}"]`), section).toBeVisible();
        }

        await expect(page.locator('cx-record-card')).toHaveCount(3);
        await expect(page.locator('cx-stat-tile').last()).toContainText('—');

        await expectNoViolations(page, testInfo, `kit-${desktop}-${theme}`);
        await picture(page, testInfo, `kit-${desktop}-${theme}`);
      });
    }
  }

  test('an open menu passes too', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await page.goto('/dev/kit');

    await page.getByRole('button', { name: /Sort:/ }).click();
    await expect(page.getByRole('menu')).toBeVisible();

    await expectNoViolations(page, testInfo, 'kit-menu');
  });
});
