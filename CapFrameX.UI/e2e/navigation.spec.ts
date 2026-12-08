import { expect, test } from '@playwright/test';

import { answerCapabilities } from './shell-stub';
import { stubService } from './stub-service';

/**
 * Getting around the shell: the rail, its shortcuts and its keyboard (UI plan 2.4, F3).
 *
 * Against the stubbed service, like the looks: this is a statement about the shell.
 */
test.describe('the rail', () => {
  test('an entry the service cannot serve stays, cannot be opened and says why', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await answerCapabilities(page, [
      { id: 'capture', state: 'unavailable', reason: 'PresentMon is not installed.' },
      { id: 'telemetry', state: 'available' },
    ]);
    await page.goto('/analysis');

    const rail = page.locator('cx-rail');
    const capture = rail.getByRole('link', { name: 'Capture' });

    await expect(capture).toBeVisible();
    await expect(capture).toHaveAttribute('aria-disabled', 'true');
    await expect(capture).toHaveAccessibleDescription('PresentMon is not installed.');
    await expect(capture).toHaveAttribute('title', 'Capture: PresentMon is not installed.');

    // The overlay was never named by the service: it is not assumed.
    await expect(rail.getByRole('link', { name: 'Overlay' })).toHaveAccessibleDescription('The service does not offer this.');
    await expect(rail.getByRole('link', { name: 'Sensor' })).not.toHaveAttribute('aria-disabled');

    // Playwright refuses to click what says it is disabled; a user can, and nothing happens.
    await capture.click({ force: true });
    await expect(page).toHaveURL(/\/analysis$/);

    await page.keyboard.press('Control+1');
    await expect(page).toHaveURL(/\/analysis$/);
  });

  test('Ctrl+1 to Ctrl+9 open the entries in order', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await answerCapabilities(page);
    await page.goto('/analysis');
    await expect(page.locator('cx-rail').getByRole('link', { name: 'Capture' })).not.toHaveAttribute('aria-disabled');

    const expected = ['capture', 'analysis', 'overlay', 'comparison', 'aggregation', 'sensor', 'report', 'cloud', 'settings'];

    for (const [index, path] of expected.entries()) {
      await page.keyboard.press(`Control+${index + 1}`);
      await expect(page).toHaveURL(new RegExp(`/${path}$`));
    }
  });

  test('Tab reaches the rail once, the arrow keys move inside it, Enter opens', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await answerCapabilities(page);
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);

    // From the header's search into the rail: the stop is the open view.
    await page.locator('cx-shell-header').getByRole('button', { name: /Search captures/ }).focus();
    await page.keyboard.press('Tab');
    await expect(page.locator('cx-rail').getByRole('link', { name: 'Analysis' })).toBeFocused();

    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await expect(page.locator('cx-rail').getByRole('link', { name: 'Comparison' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/comparison$/);

    // The app mode's menu button is a stop of its own at the rail's foot; the next Tab is the view.
    await page.locator('cx-rail').getByRole('link', { name: 'Analysis' }).click();
    await expect(page.getByRole('option')).toHaveCount(8);
    await page.keyboard.press('Tab');
    await expect(page.locator('cx-rail').getByRole('button', { name: 'App mode: Full' })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(page.getByRole('searchbox', { name: 'Search captures' })).toBeFocused();
  });
});
