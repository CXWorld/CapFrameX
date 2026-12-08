import { Page, TestInfo, expect, test } from '@playwright/test';

import { ABOUT, answerCapabilities, answerSettingsPages } from './shell-stub';
import { stubService } from './stub-service';

/**
 * Settings by category, as the mockup's Settings view draws them (UI plan 4, F8).
 */

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

async function open(page: Page, path: string, desktop = 'windows', theme: 'dark' | 'light' = 'dark'): Promise<void> {
  await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? 'system' : 'custom' }, theme });
  await answerCapabilities(page);
  await answerSettingsPages(page);
  await page.goto(path);
}

test.describe('settings', () => {
  test('the categories are the list, Appearance opens first, and only pages with settings are listed', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await open(page, '/settings');

    await expect(page).toHaveURL(/\/settings\/appearance$/);
    await expect(page).toHaveTitle('Settings — CapFrameX');

    const categories = page.getByRole('navigation', { name: 'Settings categories' }).getByRole('link');

    await expect(categories).toHaveText(['Appearance', 'Analysis', 'Paths and storage', 'About']);
    await expect(categories.first()).toHaveAttribute('aria-current', 'page');
    await expect(page.locator('cx-page-header h1')).toHaveText('Appearance');

    // The list is a context list: its edge can be dragged like the record library's.
    await expect(page.getByRole('separator', { name: 'Width of the list' })).toBeVisible();

    // Its foot names the configuration folder.
    await expect(page.locator('cx-settings-categories footer')).toContainText(ABOUT.paths.configurationDirectory);

    await categories.nth(1).click();
    await expect(page).toHaveURL(/\/settings\/analysis$/);
    await expect(page.locator('cx-page-header h1')).toHaveText('Analysis');
  });

  test('the search finds a page by the settings on it', async ({ page }) => {
    await open(page, '/settings');

    await page.getByRole('searchbox', { name: 'Search settings' }).fill('stutter');

    const categories = page.getByRole('navigation', { name: 'Settings categories' }).getByRole('link');

    await expect(categories).toHaveText(['Analysis']);

    await page.getByRole('searchbox', { name: 'Search settings' }).fill('nothing like it');
    await expect(categories).toHaveCount(0);
    await expect(page.locator('cx-settings-categories .note')).toContainText('No setting is called');
  });

  test('the theme is a radio group of pictures, and a change is saved', async ({ page }) => {
    await open(page, '/settings/appearance');

    const themes = page.getByRole('radiogroup', { name: 'Theme' });

    await expect(themes.getByRole('radio', { name: 'Dark' })).toHaveAttribute('aria-checked', 'true');

    const saved = page.waitForRequest((request) => request.url().endsWith('/api/settings') && request.method() === 'PATCH');

    await themes.getByRole('radio', { name: 'Light' }).click();

    expect((await saved).postDataJSON()).toEqual({ appearance: { theme: 'light' } });
    await expect(page.locator('html')).toHaveAttribute('data-cx-theme', 'light');

    // The arrow keys move the choice, and the keyboard with it.
    await themes.getByRole('radio', { name: 'Light' }).focus();
    await page.keyboard.press('ArrowRight');
    await expect(themes.getByRole('radio', { name: 'Dark' })).toBeFocused();
    await expect(page.locator('html')).toHaveAttribute('data-cx-theme', 'dark');
  });

  test('"Reset this page" puts back what the service says a fresh installation has', async ({ page }) => {
    await open(page, '/settings/analysis');

    const patches: unknown[] = [];

    page.on('request', (request) => {
      if (request.url().endsWith('/api/settings') && request.method() === 'PATCH') {
        patches.push(request.postDataJSON());
      }
    });

    await page.getByRole('button', { name: 'Reset this page' }).click();

    await expect.poll(() => patches.length).toBe(1);
    expect(patches[0]).toEqual({
      analysis: {
        stutteringFactor: 2.5,
        stutteringThreshold: 25,
        movingAverageWindowSize: 100,
        intervalAverageWindowTime: 500,
        fpsValuesRoundingDigits: 1,
        outlierMethod: 'None',
        lShapeMetric: 'Frametimes',
      },
    });
  });

  test('a number the service refuses goes back to what it was', async ({ page }) => {
    await open(page, '/settings/analysis');
    await page.route('**/api/settings', (route) =>
      route.request().method() === 'PATCH'
        ? route.fulfill({
            status: 400,
            contentType: 'application/problem+json',
            body: JSON.stringify({ title: 'The settings were not changed.', detail: 'stutteringFactor has to be greater than 1.' }),
          })
        : route.fallback(),
    );

    const field = page.getByRole('spinbutton', { name: 'Stuttering factor' });

    await expect(field).toHaveValue('2.5');
    await field.fill('0.5');
    await field.press('Tab');

    await expect(field).toHaveValue('2.5');
    await expect(page.locator('cx-status-bar')).toContainText('The settings were not changed.');
  });

  test('About names the version and the folders', async ({ page }) => {
    await open(page, '/settings/about');

    await expect(page.locator('cx-page-header h1')).toHaveText('About');
    await expect(page.getByRole('button', { name: 'Reset this page' })).toHaveCount(0);
    await expect(page.locator('cx-about-page')).toContainText('2.0.0-preview');
    await expect(page.locator('cx-about-page')).toContainText(ABOUT.paths.configurationDirectory);
    await expect(page.locator('cx-about-page')).toContainText(ABOUT.paths.logDirectory);
  });

  test('a compact window chooses the category at the top of the page', async ({ page }) => {
    await page.setViewportSize({ width: 420, height: 640 });
    await open(page, '/settings?cx-mode=capture');

    await expect(page.locator('cx-settings-categories')).toHaveCount(0);
    await page.getByRole('combobox', { name: 'Settings category' }).selectOption('analysis');
    await expect(page).toHaveURL(/\/settings\/analysis$/);

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBe(0);
  });

  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`Appearance in the ${desktop} look, ${theme}`, async ({ page }, testInfo) => {
        await page.setViewportSize({ width: 1280, height: 800 });
        await open(page, '/settings/appearance', desktop, theme);

        await expect(page.getByRole('radiogroup', { name: 'Theme' })).toBeVisible();
        await expect(page.locator('cx-settings-categories footer')).toContainText('Configuration');

        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        expect(overflow).toBe(0);

        await picture(page, testInfo, `settings-${desktop}-${theme}`);
      });
    }
  }
});
