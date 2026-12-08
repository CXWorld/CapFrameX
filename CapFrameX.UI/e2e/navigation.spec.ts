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
    await expect(rail.getByRole('link', { name: 'Sensors' })).not.toHaveAttribute('aria-disabled');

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
      // Settings opens at its first page.
      await expect(page).toHaveURL(new RegExp(`/${path}(/[a-z]+)?$`));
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
    await expect(page.locator('cx-rail').getByRole('link', { name: 'Compare' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/comparison$/);

    // The app mode's menu button is a stop of its own at the rail's foot; the next Tab is the view.
    await page.locator('cx-rail').getByRole('link', { name: 'Analysis' }).click();
    await expect(page.getByRole('option')).toHaveCount(8);
    await page.keyboard.press('Tab');
    await expect(page.locator('cx-rail').getByRole('button', { name: 'App mode: Full' })).toBeFocused();
    await page.keyboard.press('Tab');
    // Which control of the record list that is belongs to the list; here it only has to be in it.
    await expect(page.locator('cx-record-library :focus')).toHaveCount(1);
  });
});

test.describe('the context list', () => {
  /** How wide the list is drawn. Polled: a change is drawn on the next frame, not at once. */
  async function listWidth(page: import('@playwright/test').Page): Promise<number> {
    return (await page.locator('cx-record-library').boundingBox())!.width;
  }

  test('its edge can be dragged within limits, is remembered, and a double click resets it', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);

    const splitter = page.getByRole('separator', { name: 'Width of the list' });

    await expect.poll(() => listWidth(page)).toBe(272);
    await expect(splitter).toHaveAttribute('aria-valuenow', '272');

    const box = (await splitter.boundingBox())!;
    const x = box.x + box.width / 2;
    const y = box.y + 200;

    await page.mouse.move(x, y);
    await page.mouse.down();
    await page.mouse.move(x + 60, y, { steps: 6 });
    await page.mouse.up();

    await expect.poll(() => listWidth(page)).toBe(332);
    await expect(splitter).toHaveAttribute('aria-valuenow', '332');

    // The GNOME header and every other view read the same width.
    await page.reload();
    await expect(page.getByRole('option')).toHaveCount(8);
    await expect.poll(() => listWidth(page)).toBe(332);

    // Past the limit, it stops at it.
    const moved = (await splitter.boundingBox())!;
    await page.mouse.move(moved.x + 3, y);
    await page.mouse.down();
    await page.mouse.move(moved.x + 600, y, { steps: 6 });
    await page.mouse.up();
    await expect.poll(() => listWidth(page)).toBe(420);

    await splitter.dblclick();
    await expect.poll(() => listWidth(page)).toBe(272);
  });

  test('the keyboard reaches the edge after the workspace and moves it', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);

    const splitter = page.getByRole('separator', { name: 'Width of the list' });

    await splitter.focus();
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('Shift+ArrowRight');
    await expect.poll(() => listWidth(page)).toBe(272 + 8 + 40);

    await page.keyboard.press('Home');
    await expect.poll(() => listWidth(page)).toBe(220);

    await page.keyboard.press('Enter');
    await expect.poll(() => listWidth(page)).toBe(272);
  });

  test('on GNOME the header of the workspace pane starts where the list now ends', async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem('cx.list-width', '300'));
    await stubService(page, { desktop: { desktop: 'gnome' } });
    await page.goto('/analysis');
    await expect(page.getByRole('option')).toHaveCount(8);

    await expect.poll(() => listWidth(page)).toBe(300);
    expect((await page.locator('cx-shell-header').boundingBox())!.x).toBe(64 + 300);
  });

  test('a view without a list has no edge to drag, nor has a compact window', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await page.goto('/report');
    await expect(page.locator('cx-page-header')).toContainText('Report');
    await expect(page.getByRole('separator', { name: 'Width of the list' })).toHaveCount(0);

    await page.goto('/settings?cx-mode=capture');
    await expect(page.locator('cx-page-header')).toContainText('Appearance');
    await expect(page.getByRole('separator', { name: 'Width of the list' })).toHaveCount(0);
  });
});
