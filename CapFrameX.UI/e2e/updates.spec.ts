import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { LOOKS, expectNoSidewaysScroll, nameOf, stubOptionsOf } from './narrow';
import { answerCapabilities, answerSettingsPages, answerSettingsSections } from './shell-stub';
import { stubService } from './stub-service';
import { BETA, NEWER, OLDER, StubUpdates, answerUpdates } from './updates-stub';

/** Updates of CapFrameX by itself: the hint in the status bar and the page in the settings. */

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

async function open(page: Page, start: object = {}, path = '/settings/updates', refusal?: string): Promise<StubUpdates> {
  await page.setViewportSize({ width: 1280, height: 800 });
  await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
  await answerCapabilities(page);
  await answerSettingsPages(page);
  await answerSettingsSections(page);

  const updates = await answerUpdates(page, start, refusal);

  await page.goto(path);

  return updates;
}

test.describe('updates', () => {
  test('the status bar names a newer version and leads to it', async ({ page }) => {
    const updates = await open(page, {}, '/analysis');
    const hint = page.locator('cx-status-bar').getByRole('link', { name: 'Update 2.1.0.3' });

    await hint.click();
    await expect(page).toHaveURL(/\/settings\/updates$/);
    await expect(page.locator('cx-page-header h1')).toHaveText('Updates');

    // Not what somebody chose himself, and not that there is nothing.
    await updates.say({ release: OLDER });
    await expect(page.locator('cx-status-bar').getByRole('link')).toHaveCount(0);
    await updates.say({ release: null, state: 'current' });
    await expect(page.locator('cx-status-bar').getByRole('link')).toHaveCount(0);
  });

  test('it is downloaded, can be stopped, and is installed by a click of its own', async ({ page }, testInfo) => {
    const updates = await open(page);
    const release = page.locator('cx-card.release');

    await expect(page.locator('cx-updates-page').getByRole('status').first()).toContainText('There is a newer version. Checked 26 Dec 2026');
    await expect(release).toContainText('Released 24 Dec 2026 · 178 MB');
    await expect(release.getByRole('listitem')).toHaveText(NEWER.highlights);
    await picture(page, testInfo, 'updates-available');

    await release.getByRole('button', { name: 'Download' }).click();
    await expect(release.getByRole('progressbar', { name: 'Download' })).toHaveAttribute('aria-valuenow', '42');
    await updates.say({ percent: 77 });
    await expect(release.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '77');
    await expect(page.getByRole('button', { name: 'Check for updates' })).toBeDisabled();
    await picture(page, testInfo, 'updates-downloading');

    await release.getByRole('button', { name: 'Cancel' }).click();
    await release.getByRole('button', { name: 'Download' }).click();
    await updates.say({ state: 'ready', percent: null });
    expect(updates.asked).toEqual(['POST /download 2.1.0.3', 'DELETE /download', 'POST /download 2.1.0.3']);
    await picture(page, testInfo, 'updates-ready');

    await release.getByRole('button', { name: 'Install and restart' }).click();
    await expect(release).toContainText('CapFrameX closes and opens again by itself.');
    expect(updates.asked.at(-1)).toBe('POST /install 2.1.0.3');

    // Still here: nothing was replaced, and it says why.
    await updates.say({ state: 'ready', detail: 'The setup was cancelled. Nothing was changed.' });
    await expect(release.getByRole('alert')).toHaveText('The setup was cancelled. Nothing was changed.');
  });

  test('an installation that is refused says why and changes nothing', async ({ page }) => {
    await open(page, { state: 'ready' }, undefined, 'A capture is running. The update can be installed once it is stored.');

    await page.getByRole('button', { name: 'Install and restart' }).click();
    await expect(page.locator('cx-status-bar')).toContainText('A capture is running.');
    await expect(page.getByRole('button', { name: 'Install and restart' })).toBeVisible();
  });

  test('every other version can be had, and an older one says what that means', async ({ page }) => {
    const updates = await open(page);
    const others = page.getByRole('combobox', { name: 'Version' });

    await expect(others.getByRole('option')).toHaveText(['2.2.0.1, beta', '2.0.0.0, older']);
    await others.selectOption(OLDER.version);
    await page.locator('cx-card', { hasText: 'Other versions' }).getByRole('button', { name: 'Download' }).click();
    expect(updates.asked).toEqual(['POST /download 2.0.0.0']);

    await updates.say({ state: 'ready', percent: null });
    await expect(page.locator('cx-card.release')).toContainText('Older than yours');
    await expect(page.locator('cx-card.release')).toContainText('Windows asks you before.');
    await expect(others.getByRole('option')).toHaveText(['2.2.0.1, beta', '2.1.0.3']);
  });

  test('looking by itself and betas are settings, and betas are looked for at once', async ({ page }) => {
    const updates = await open(page, { state: 'current', release: null, releases: [] });

    await expect(page.locator('cx-updates-page')).toContainText('This is the newest version.');
    await page.getByRole('switch', { name: 'Look by itself' }).click();
    await expect(page.getByRole('switch', { name: 'Look by itself' })).toHaveAttribute('aria-checked', 'false');
    expect(updates.asked).toEqual([]);

    await page.getByRole('switch', { name: 'Offer betas' }).click();
    await expect.poll(() => updates.asked).toEqual(['POST /check']);
    await updates.say({ state: 'available', release: BETA });
    await expect(page.locator('cx-card.release')).toContainText('Beta');
  });

  test('where something else updates CapFrameX the page says what, and offers nothing', async ({ page }) => {
    await open(page, { state: 'unavailable', detail: 'CapFrameX came with a package of this system, which brings its updates too.', release: null, releases: null });

    await expect(page.locator('cx-updates-page')).toContainText('CapFrameX came with a package of this system');
    await expect(page.locator('cx-updates-page').getByRole('button')).toHaveCount(0);
    await expect(page.locator('cx-updates-page').getByRole('switch')).toHaveCount(0);
  });

  for (const look of LOOKS) {
    test(`${nameOf(look)}: every state fits a narrow window and can be read`, async ({ page }, testInfo) => {
      await stubService(page, stubOptionsOf(look));
      await answerCapabilities(page);
      await answerSettingsPages(page);
      await answerSettingsSections(page, { theme: look.theme });
      const updates = await answerUpdates(page);

      await page.setViewportSize({ width: 420, height: 640 });
      await page.goto('/settings/updates?cx-mode=capture');

      for (const state of [{}, { state: 'downloading', percent: 42 }, { state: 'ready', release: OLDER }, { state: 'failed', detail: 'The update could not be downloaded.' }, { state: 'installing' }]) {
        await updates.say(state);
        await expect(page.locator('cx-card.release')).toBeVisible();
        await expectNoSidewaysScroll(page);
      }

      await updates.say({ state: 'ready', detail: 'The setup was cancelled. Nothing was changed.' });
      await picture(page, testInfo, `updates-${look.desktop}-${look.theme}`);
      await expectNoViolations(page, testInfo, `updates-${look.desktop}-${look.theme}`);
    });
  }
});
