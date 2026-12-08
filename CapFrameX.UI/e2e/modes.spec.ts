import { Page, TestInfo, expect, test } from '@playwright/test';

import { answerCapabilities, nameStartMode } from './shell-stub';
import { stubService } from './stub-service';

/**
 * The app modes (UI plan 4a, F9): Full, and the compact Capture and Overlay windows.
 *
 * The compact contents of Capture and Overlay are other work packages; what is checked here is
 * the frame - which views a mode reaches, the layout the shell draws, how a mode is switched and
 * remembered.
 */

const COMPACT = { width: 420, height: 640 };

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('app modes', () => {
  test('the host names the mode: a compact window without the rail, at its own view', async ({ page }, testInfo) => {
    await page.setViewportSize(COMPACT);
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await answerCapabilities(page);
    await nameStartMode(page, 'capture');
    await page.goto('/');

    await expect(page).toHaveURL(/\/capture$/);
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
    await expect(page.locator('cx-rail')).toHaveCount(0);
    await expect(page.locator('cx-page-header')).toContainText('Capture');

    const header = page.locator('cx-shell-header');

    await expect(header.getByRole('button', { name: 'Switch to the full application' })).toBeVisible();
    await expect(header.getByRole('button', { name: 'Main menu' })).toBeVisible();
    await expect(header.getByRole('button', { name: 'Close' })).toBeVisible();
    await expect(header.getByRole('button', { name: /Search captures/ })).toHaveCount(0);
    await expect(page.locator('cx-status-bar')).toContainText('Service connected');
    await expect(page.locator('cx-status-bar')).toContainText('Mode: Capture');

    // The window is the compact one, and nothing in it is wider.
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBe(0);

    await picture(page, testInfo, 'capture-compact-windows');
  });

  test('a view the mode hides cannot be opened, by address or shortcut', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await answerCapabilities(page);
    await page.goto('/analysis?cx-mode=capture');

    await expect(page).toHaveURL(/\/capture$/);

    // The mode's entries, counted from one: Capture, Settings.
    await page.keyboard.press('Control+2');
    await expect(page).toHaveURL(/\/settings\/appearance$/);
    await page.keyboard.press('Control+3');
    await expect(page).toHaveURL(/\/settings\/appearance$/);

    await page.goto('/comparison?cx-mode=capture');
    await expect(page).toHaveURL(/\/capture$/);
  });

  test('the main menu of a compact window holds its views and the modes', async ({ page }) => {
    await page.setViewportSize(COMPACT);
    await stubService(page, { desktop: { desktop: 'kde' } });
    await answerCapabilities(page);
    await page.goto('/overlay?cx-mode=overlay');

    await page.locator('cx-shell-header').getByRole('button', { name: 'Main menu' }).click();

    const menu = page.getByRole('menu');

    await expect(menu.getByRole('menuitem')).toHaveText(['Overlay', 'Sensor', 'Settings']);
    await expect(menu.getByRole('menuitemradio', { name: 'Overlay' })).toHaveAttribute('aria-checked', 'true');

    await menu.getByRole('menuitem', { name: 'Sensor' }).click();
    await expect(page).toHaveURL(/\/sensor$/);
  });

  test('the switch at the foot of the rail: to Capture and back, saved with the settings', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await answerCapabilities(page);
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);
    await expect(page.locator('cx-status-bar')).toContainText('Mode: Full');

    const saved = page.waitForRequest((request) => request.url().endsWith('/api/settings') && request.method() === 'PATCH');

    await page.locator('cx-rail').getByRole('button', { name: 'App mode: Full' }).click();
    await picture(page, testInfo, 'mode-menu');
    await page.getByRole('menuitemradio', { name: 'Capture' }).click();

    expect((await saved).postDataJSON()).toEqual({ window: { mode: 'capture' } });
    await expect(page).toHaveURL(/\/capture$/);
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
    await expect(page.locator('cx-rail')).toHaveCount(0);

    // Remembered: the next start opens in the mode, before the service has said anything.
    await page.reload();
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');

    await page.locator('cx-shell-header').getByRole('button', { name: 'Switch to the full application' }).click();
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'full');
    await expect(page.locator('cx-rail')).toBeVisible();
    // Full keeps the view that was open.
    await expect(page).toHaveURL(/\/capture$/);
  });

  test('the settings switch the mode too', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'gnome' } });
    await answerCapabilities(page);
    await page.goto('/settings');

    await page.getByRole('radiogroup', { name: 'App mode' }).getByRole('radio', { name: 'Overlay' }).click();

    await expect(page).toHaveURL(/\/overlay$/);
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
  });

  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`the compact frame in the ${desktop} look, ${theme}`, async ({ page }, testInfo) => {
        await page.setViewportSize(COMPACT);
        await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? 'system' : 'custom' }, theme });
        await answerCapabilities(page);
        await page.goto('/capture?cx-mode=capture');

        await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
        await expect(page.locator('cx-page-header')).toContainText('Capture');
        await expect(page.locator('cx-shell-header').getByRole('button', { name: 'Main menu' })).toBeVisible();

        if (desktop === 'gnome') {
          // The view's name is the header bar's title; there is no status bar.
          await expect(page.locator('cx-shell-header .title')).toHaveText('Capture');
          await expect(page.locator('cx-status-bar .mode')).toBeHidden();
        } else {
          await expect(page.locator('cx-status-bar')).toContainText('Mode: Capture');
        }

        if (desktop === 'kde') {
          await expect(page.locator('cx-shell-header').getByRole('button', { name: 'Full mode' })).toBeVisible();
        }

        await picture(page, testInfo, `compact-${desktop}-${theme}`);
      });
    }
  }
});
