import { Page, TestInfo, expect, test } from '@playwright/test';

import { api, patch, serviceIsRunning } from './service';

interface RecordsPage {
  records: { id: string; name: string; gameName?: string | null }[];
  total: number;
}

interface Settings {
  analysis: { metrics: string[] };
  appearance: { theme: string; adaptToDesktop: boolean };
  window?: { mode: string };
}

/** What the record library asks for. */
const PAGE_SIZE = 200;

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

/**
 * The shell against the running service and the user's own captures.
 *
 * `looks.spec.ts` answers the API itself, which proves the shell and says nothing about the seam:
 * whether the list shows what the service has, whether a record opens, whether a setting that the
 * shell acts on survives the round trip. Like the chart gate this reports itself skipped where no
 * service is running, so a green run is no evidence that it looked at anything.
 */
test.describe('the shell against the running service', () => {
  test.skip(!serviceIsRunning(), 'No CapFrameX service is running.');

  test('the library lists what the service has, and the first capture opens', async ({ page }, testInfo) => {
    const listed = await api<RecordsPage>(`/api/records?take=${PAGE_SIZE}`);
    const settings = await api<Settings>('/api/settings');

    expect(listed.total, 'the service has no records to show').toBeGreaterThan(0);

    await page.goto('/analysis');

    await expect(page.getByRole('option')).toHaveCount(Math.min(listed.total, PAGE_SIZE), { timeout: 15_000 });
    await expect(page.locator('cx-record-library .count')).toHaveText(String(listed.total));

    // The first capture opens by itself: the game it recorded, its chart, the tiles the settings
    // ask for.
    await expect(page.locator('cx-page-header h1')).toHaveText(listed.records[0].gameName || listed.records[0].name);
    await expect(page.locator('cx-chart canvas').first()).toBeVisible({ timeout: 15_000 });
    await expect(page.locator('cx-stat-tile')).toHaveCount(settings.analysis.metrics.length);
    await expect(page.locator('cx-status-bar, cx-shell-header .state').first()).toContainText('Service connected');

    await picture(page, testInfo, 'real-default');
  });

  for (const desktop of ['windows', 'gnome', 'kde']) {
    test(`the ${desktop} look holds real captures`, async ({ page }, testInfo) => {
      const listed = await api<RecordsPage>(`/api/records?take=${PAGE_SIZE}`);
      const settings = await api<Settings>('/api/settings');

      test.skip(!settings.appearance.adaptToDesktop, 'Adapting to the desktop is turned off in this service.');

      // No host here, so the address names the desktop (core/host/desktop.ts).
      await page.goto(`/analysis?cx-desktop=${desktop}&cx-titlebar=custom`);

      await expect(page.locator('html')).toHaveAttribute('data-cx-skin', desktop);
      await expect(page.getByRole('option')).toHaveCount(Math.min(listed.total, PAGE_SIZE), { timeout: 15_000 });
      await expect(page.locator('cx-chart canvas').first()).toBeVisible({ timeout: 15_000 });
      await expect(page.locator('cx-window-buttons button')).toHaveCount(3);

      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

      expect(overflow, 'the page scrolls sideways').toBe(0);
      await picture(page, testInfo, `real-${desktop}`);
    });
  }

  test('turning adapting off goes through the service and holds across a reload', async ({ page }) => {
    const before = await api<Settings>('/api/settings');

    test.skip(!before.appearance.adaptToDesktop, 'Adapting to the desktop is turned off in this service.');

    try {
      await page.goto('/settings?cx-desktop=kde');
      await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'kde');

      await page.getByRole('switch', { name: 'Adapt to the desktop' }).click();

      await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'cx');
      await expect.poll(async () => (await api<Settings>('/api/settings')).appearance.adaptToDesktop).toBe(false);

      // The service remembers it, and the page starts with it instead of adapting first.
      await page.reload();
      await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'cx');
      await expect(page.getByRole('switch', { name: 'Adapt to the desktop' })).toHaveAttribute('aria-checked', 'false');

      await page.getByRole('switch', { name: 'Adapt to the desktop' }).click();

      await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'kde');
      await expect.poll(async () => (await api<Settings>('/api/settings')).appearance.adaptToDesktop).toBe(true);
    } finally {
      // Whatever happened above, the user's setting is what it was.
      await patch('/api/settings', { appearance: { adaptToDesktop: before.appearance.adaptToDesktop } });
    }
  });

  test('a switch of the app mode goes through the service and opens the next start in it', async ({ page }) => {
    const before = await api<Settings>('/api/settings');

    test.skip(before.window === undefined, 'This service does not know the app modes yet.');
    test.skip(before.window!.mode !== 'full', 'The service is not in the full mode; nothing is changed.');

    try {
      await page.goto('/analysis');
      await page.locator('cx-rail').getByRole('button', { name: 'App mode: Full' }).click();
      await page.getByRole('menuitemradio', { name: 'Capture' }).click();

      await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
      await expect.poll(async () => (await api<Settings>('/api/settings')).window?.mode).toBe('capture');

      // A fresh page without the page's own memory: the service's word alone opens it compact.
      await page.evaluate(() => localStorage.clear());
      await page.goto('/');
      await expect(page).toHaveURL(/\/capture$/);
      await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');

      await page.locator('cx-shell-header').getByRole('button', { name: 'Switch to the full application' }).click();
      await expect.poll(async () => (await api<Settings>('/api/settings')).window?.mode).toBe('full');
    } finally {
      await patch('/api/settings', { window: { mode: before.window!.mode } });
    }
  });
});
