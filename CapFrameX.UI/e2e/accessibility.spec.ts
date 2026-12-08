import { Page, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { answerCapabilities, answerSettingsPages } from './shell-stub';
import { stubService } from './stub-service';

/**
 * axe over the main routes of the production build, in every look and theme (UI plan F2).
 *
 * The kit page is checked in `kit.spec.ts`; these are the views as they ship. The placeholders of
 * the views other tracks build are among them, so the frame around them is checked as well.
 */

const ROUTES = ['/analysis', '/capture', '/settings/appearance', '/settings/analysis', '/settings/paths', '/settings/about'];

async function ready(page: Page, route: string): Promise<void> {
  if (route === '/analysis') {
    await expect(page.getByRole('option')).toHaveCount(8);
    await expect(page.locator('cx-stat-tile').first()).toBeVisible();
  } else {
    await expect(page.locator('cx-page-header h1')).toBeVisible();
  }
}

test.describe('accessibility', () => {
  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`the main routes in the ${desktop} look, ${theme}`, async ({ page }, testInfo) => {
        await page.setViewportSize({ width: 1280, height: 800 });
        await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? 'system' : 'custom' }, theme });
        await answerCapabilities(page, [{ id: 'capture', state: 'available' }, { id: 'telemetry', state: 'unavailable', reason: 'PawnIO is not installed.' }]);
        await answerSettingsPages(page);

        for (const route of ROUTES) {
          await page.goto(route);
          await ready(page, route);
          await expectNoViolations(page, testInfo, `${desktop}-${theme}${route.replace(/\//g, '-')}`);
        }
      });
    }
  }

  test('a compact window', async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 420, height: 640 });
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await answerCapabilities(page);
    await answerSettingsPages(page);
    await page.goto('/capture?cx-mode=capture');
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');

    await expectNoViolations(page, testInfo, 'compact-capture');
  });
});
