import { Page, TestInfo, expect, test } from '@playwright/test';

import { stubService } from './stub-service';

/**
 * The looks (UI plan 6.3, decision D11): what the shell does on each desktop.
 *
 * Against a stubbed service, unlike the chart gate, because this is a statement about the shell
 * and the stylesheets: it has to hold on a runner without a service, and its pictures - attached
 * to every run - have to be the same each time. The desktop is reported the way the host will
 * report it, on `window.__CX__.desktop`.
 */

const RAIL = 64;
const LIST = 272;

/** Keeps a picture of the page with the run: written beside the results and attached to the report. */
async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('looks', () => {
  test('Windows 11: a title bar across the window, with the window buttons when the page draws the frame', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await page.goto('/analysis');

    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'windows');
    await expect(page.getByRole('option')).toHaveCount(8);

    const header = page.locator('cx-shell-header');
    const box = (await header.boundingBox())!;

    expect(box.x).toBe(0);
    expect(box.width).toBe(page.viewportSize()!.width);
    await expect(header).toContainText('CapFrameX');
    await expect(header).toContainText('Analysis');
    await expect(header.getByRole('button', { name: 'Close' })).toBeVisible();
    await expect(header.getByRole('button', { name: 'Minimize' })).toBeVisible();
    await expect(page.locator('cx-status-bar')).toContainText('Service connected');
    await expect(page).toHaveTitle('Analysis — CapFrameX');

    await picture(page, testInfo, 'windows');
  });

  test('the status bar says what of the PC changes a measurement, where there is room', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await page.route('**/api/app/system', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ resizableBar: 'Enabled', hardwareScheduling: 'Enabled', gameMode: 'Disabled', complete: true }),
      }),
    );
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/analysis');

    const switches = page.locator('cx-status-bar .switches');
    await expect(switches.locator('> span')).toHaveText(['ReBAR: on', 'HAGS: on', 'Game Mode: off'], { timeout: 10_000 });
    await expect(switches.getByTitle('Hardware-accelerated GPU scheduling: on')).toBeVisible();
    await picture(page, testInfo, 'status-bar');

    await page.setViewportSize({ width: 700, height: 800 });
    await expect(switches).toBeHidden();
    await expect(page.locator('cx-status-bar .mode')).toBeVisible();
  });

  test('the window buttons sit where the desktop keeps them, in its order', async ({ page }, testInfo) => {
    // GNOME set to "close,minimize,maximize:" - the buttons on the left, close first.
    await stubService(page, {
      desktop: { desktop: 'gnome', titleBar: 'custom', windowButtons: ['close', 'minimize', 'maximize'], windowButtonsSide: 'left' },
    });
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);

    const header = page.locator('cx-shell-header');
    const buttons = header.locator('cx-window-buttons button');
    const search = (await header.getByRole('button', { name: /Search captures/ }).boundingBox())!;
    const close = (await header.getByRole('button', { name: 'Close' }).boundingBox())!;

    await expect(buttons).toHaveCount(3);
    expect(await buttons.evaluateAll((all) => all.map((button) => button.getAttribute('aria-label')))).toEqual([
      'Close',
      'Minimize',
      'Maximize',
    ]);
    expect(close.x + close.width).toBeLessThan(search.x);
    // They start the workspace pane's header, which still starts where the list ends.
    expect(close.x).toBeGreaterThanOrEqual(RAIL + LIST);
    await picture(page, testInfo, 'gnome-buttons-left');

    // The same desktop with the buttons on the right, as GNOME has them by default.
    await stubService(page, { desktop: { desktop: 'gnome', titleBar: 'custom', windowButtonsSide: 'right' } });
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);

    const right = (await header.getByRole('button', { name: 'Close' }).boundingBox())!;

    expect(right.x).toBeGreaterThan(search.x + search.width);
    expect(right.x + right.width).toBeGreaterThan(page.viewportSize()!.width - 40);
  });

  test('in a browser tab nobody draws window buttons', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await page.goto('/analysis');

    await expect(page.locator('cx-shell-header')).toContainText('CapFrameX');
    await expect(page.locator('cx-window-buttons')).toHaveCount(0);
  });

  test('GNOME: a header bar per pane, the logo on the rail, no status bar', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'gnome', titleBar: 'custom' } });
    await page.goto('/analysis');

    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'gnome');
    await expect(page.getByRole('option')).toHaveCount(8);

    // The header belongs to the workspace pane: it starts where the list ends.
    const header = (await page.locator('cx-shell-header').boundingBox())!;

    expect(header.x).toBe(RAIL + LIST);
    expect(header.y).toBe(0);

    // The list's heading is its pane's header and as tall as the one beside it.
    const heading = (await page.locator('cx-record-library header').boundingBox())!;

    expect(heading.y).toBe(0);
    expect(heading.height).toBe(header.height);

    await expect(page.locator('cx-rail cx-logo')).toBeVisible();
    await expect(page.locator('cx-shell-header cx-logo')).toHaveCount(0);

    // No status bar: the state of the service is a pill in the header.
    await expect(page.locator('cx-shell-header .state')).toContainText('Service connected');
    await expect(page.locator('cx-status-bar .service')).toBeHidden();

    // Nothing of the workspace lies under the header.
    const title = (await page.locator('cx-page-header').boundingBox())!;

    expect(title.y).toBeGreaterThanOrEqual(header.y + header.height);

    await picture(page, testInfo, 'gnome');
  });

  test('KDE Plasma: a toolbar under the frame KWin draws, the search at its end', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'kde', titleBar: 'system' } });
    await page.goto('/analysis');

    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'kde');
    await expect(page.getByRole('option')).toHaveCount(8);

    const header = page.locator('cx-shell-header');
    const search = (await header.getByRole('button', { name: /Search captures/ }).boundingBox())!;

    expect(search.x + search.width).toBeGreaterThan(page.viewportSize()!.width - 40);
    await expect(header.locator('cx-window-buttons')).toHaveCount(0);
    await expect(page.locator('cx-status-bar')).toContainText('Service connected');
    await expect(page).toHaveTitle('Analysis — CapFrameX');

    await picture(page, testInfo, 'kde');
  });

  test('a desktop without a look of its own gets the uniform one', async ({ browser }, testInfo) => {
    // A Linux browser, so nothing is recognised from the user agent either - whatever machine
    // runs the test.
    const context = await browser.newContext({
      baseURL: testInfo.project.use.baseURL,
      viewport: { width: 1440, height: 900 },
      userAgent: 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36',
    });
    const page = await context.newPage();

    await stubService(page, { desktop: { desktop: 'cosmic' } });
    await page.goto('/analysis');

    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'cx');
    await expect(page.getByRole('option')).toHaveCount(8);
    await picture(page, testInfo, 'uniform');
    await context.close();
  });

  test('with adapting turned off the look is the uniform one on every desktop', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'gnome' }, adaptToDesktop: false });
    await page.goto('/analysis');

    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'cx');
    await expect(page.locator('cx-status-bar')).toContainText('Service connected');
    expect((await page.locator('cx-shell-header').boundingBox())!.x).toBe(0);

    await picture(page, testInfo, 'gnome-uniform');
  });

  test('the switch in the settings changes the look at once', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'kde' } });
    await page.goto('/settings');

    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'kde');
    await picture(page, testInfo, 'kde-settings');

    await page.getByRole('switch', { name: 'Adapt to the desktop' }).click();
    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'cx');

    await page.getByRole('switch', { name: 'Adapt to the desktop' }).click();
    await expect(page.locator('html')).toHaveAttribute('data-cx-skin', 'kde');
  });

  test('the light theme reaches every look', async ({ page }, testInfo) => {
    for (const desktop of ['windows', 'gnome', 'kde']) {
      await stubService(page, { desktop: { desktop }, theme: 'light' });
      await page.goto('/analysis');

      await expect(page.locator('html')).toHaveAttribute('data-cx-theme', 'light');
      await expect(page.getByRole('option')).toHaveCount(8);
      await picture(page, testInfo, `${desktop}-light`);
      await page.unrouteAll({ behavior: 'ignoreErrors' });
    }
  });

  test('Ctrl+K puts the cursor in the capture search from any view', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await page.goto('/settings');
    await expect(page.locator('cx-page-header')).toContainText('Appearance');

    await page.keyboard.press('Control+k');

    await expect(page).toHaveURL(/\/analysis$/);
    await expect(page.getByRole('searchbox', { name: 'Search captures' })).toBeFocused();
  });

  test('nothing is wider than the window in any look', async ({ page }) => {
    for (const desktop of ['windows', 'gnome', 'kde']) {
      await stubService(page, { desktop: { desktop } });
      await page.setViewportSize({ width: 1280, height: 800 });
      await page.goto('/analysis');
      await expect(page.getByRole('option')).toHaveCount(8);

      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

      expect(overflow, `${desktop}: the page scrolls sideways`).toBe(0);
      await page.unrouteAll({ behavior: 'ignoreErrors' });
    }
  });
});
