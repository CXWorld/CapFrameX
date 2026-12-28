import { expect, test } from '@playwright/test';

import { stubLibrary } from './library-stub';
import { stubService } from './stub-service';

/**
 * Every view that works on captures, before the first one was made: it says how to make one, and
 * does not ask to choose one from an empty list.
 */

const HOW_TO = 'No captures yet. Start a game and press the capture hotkey to make one.';

const VIEWS = [
  { path: '/analysis', request: 'Select a capture to analyse it.' },
  { path: '/comparison', request: 'Choose captures in the list' },
  { path: '/aggregation', request: 'Choose the captures to aggregate in the list.' },
  { path: '/report', request: 'Choose the captures to report' },
];

for (const { path, request } of VIEWS) {
  test(`${path} says how to make a capture while there is none`, async ({ page }, testInfo) => {
    await stubService(page);
    await stubLibrary(page, 0);
    await page.goto(path);

    const workspace = page.locator('cx-workspace');

    await expect(workspace).toContainText(HOW_TO);
    await expect(workspace).not.toContainText(request);
    await testInfo.attach(path.slice(1), { body: await page.screenshot(), contentType: 'image/png' });
  });

  test(`${path} does not say so when a search finds nothing`, async ({ page }) => {
    await stubService(page);
    await stubLibrary(page, 0);
    await page.goto(path);
    await expect(page.locator('cx-workspace')).toContainText(HOW_TO);

    await page.getByRole('searchbox', { name: 'Search captures' }).fill('something');

    await expect(page.locator('cx-workspace')).toContainText(request);
    await expect(page.locator('cx-workspace')).not.toContainText(HOW_TO);
  });
}

test('the capture statistics of the sensors say so, too', async ({ page }) => {
  await stubService(page);
  await stubLibrary(page, 0);
  await page.goto('/sensor?tab=statistics');

  await expect(page.locator('cx-capture-statistics')).toHaveText(HOW_TO);
});
