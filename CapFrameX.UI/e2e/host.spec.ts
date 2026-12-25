import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { stubHost } from './host-stub';
import { stubLibrary } from './library-stub';
import { answerCapabilities, answerSettingsPages, answerSettingsSections } from './shell-stub';
import { stubService } from './stub-service';

/**
 * What the page asks of the desktop host (UI plan 6.2), against a host that only writes it down. What the real one makes of it
 * is Q17 of `host/measure/measure.py`.
 */

const MISSING = 'The file of this capture is not there any more.';

async function openSettings(page: Page, path: string) {
  await page.setViewportSize({ width: 1280, height: 800 });
  await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
  await answerCapabilities(page);
  await answerSettingsPages(page);

  const service = await answerSettingsSections(page);

  await page.goto(path);

  return service;
}

async function look(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
  await expectNoViolations(page, testInfo, name);
}

test.describe('the desktop host', () => {
  test('the user chooses the capture folder and one to import from in a dialog of the system', async ({ page }, testInfo) => {
    const calls = await stubHost(page, { chosen: { captures: 'D:\\Captures', import: 'D:\\Old' } });
    const service = await openSettings(page, '/settings/paths');
    const browse = page.getByRole('button', { name: 'Browse…' });

    await expect(browse).toHaveCount(2);
    await browse.first().click();
    await expect(page.getByRole('textbox', { name: 'Capture folder' })).toHaveValue('D:\\Captures');
    expect(service.patches).toEqual([{ paths: { captureDirectory: 'D:\\Captures' } }]);

    await browse.last().click();
    await expect(page.getByRole('textbox', { name: 'Folder to import from' })).toHaveValue('D:\\Old');

    await page.locator('cx-paths-page').getByRole('button', { name: 'Open folder' }).click();
    expect((await calls()).filter((call) => !call.startsWith('setLayout'))).toEqual(['chooseFolder "captures"', 'chooseFolder "import"', 'openFolder "captures"']);
    await look(page, testInfo, 'host-paths');
  });

  test('a dialog that is cancelled changes nothing', async ({ page }) => {
    const calls = await stubHost(page);
    const service = await openSettings(page, '/settings/paths');

    await page.getByRole('textbox', { name: 'Folder to import from' }).fill('D:\\Typed');
    await page.getByRole('button', { name: 'Browse…' }).last().click();
    await page.getByRole('button', { name: 'Browse…' }).first().click();
    await expect.poll(async () => (await calls()).filter((call) => call.startsWith('chooseFolder')).length).toBe(2);

    await expect(page.getByRole('textbox', { name: 'Folder to import from' })).toHaveValue('D:\\Typed');
    expect(service.patches).toEqual([]);
  });

  test('the folders of CapFrameX open from the settings', async ({ page }, testInfo) => {
    const calls = await stubHost(page);
    await openSettings(page, '/settings/about');

    for (const name of ['Configuration', 'Data', 'Logs', 'Captures']) {
      await page.getByRole('button', { name: `Open the folder: ${name}` }).click();
    }

    await page.getByRole('button', { name: 'Open folder', exact: true }).click();
    expect((await calls()).filter((call) => call.startsWith('openFolder'))).toEqual(
      ['configuration', 'data', 'logs', 'captures', 'configuration'].map((folder) => `openFolder "${folder}"`),
    );
    await look(page, testInfo, 'host-about');
  });

  test('a record shows its file, or says that there is none', async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    const calls = await stubHost(page, { shown: 'missing' });

    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    const { records } = await stubLibrary(page, 12);

    await page.goto('/analysis');
    await page.locator(`cx-record-card[data-record-id="${records[1].id}"]`).click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Show file in folder' }).click();

    await expect(page.getByText(MISSING)).toBeVisible();

    // One in the database has no file to show; it can be made one.
    await page.locator(`cx-record-card[data-record-id="${records[2].id}"]`).click({ button: 'right' });
    await expect(page.getByRole('menuitem', { name: 'Export as file…' })).toBeVisible();
    await expect(page.getByRole('menuitem', { name: 'Show file in folder' })).toHaveCount(0);
    await look(page, testInfo, 'host-library');
    expect((await calls()).filter((call) => !call.startsWith('setLayout'))).toEqual([`revealRecord "${records[1].id}"`]);
  });

  for (const [came, words] of [
    ['saved:mine.zip', 'Saved mine.zip'],
    ['cancelled', '40 captures'],
    ['failed', 'CapFrameX-captures-2026-12-25T160000.zip was not saved'],
  ] as const) {
    test(`all captures go where the user says, and the list says what came of it: ${came}`, async ({ page }) => {
      await page.setViewportSize({ width: 1280, height: 800 });
      const calls = await stubHost(page, { saved: came });

      await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
      const { exports } = await stubLibrary(page, 40);
      await page.goto('/analysis');
      await page.getByRole('button', { name: 'Export all…' }).click();

      await expect.poll(async () => (await calls()).at(-1)).toBe('saved "CapFrameX-captures-2026-12-25T160000.zip"');
      await expect(page.getByRole('button', { name: 'Export all…' })).toBeDisabled();
      await expect(page.locator('cx-record-library footer')).toContainText(words);
      await expect(page.getByRole('button', { name: 'Export all…' })).toBeEnabled();
      expect(exports).toEqual(['all']);
    });
  }

  for (const [came, words] of [
    ['saved:mine.csv', 'Saved mine.csv'],
    ['cancelled', ''],
    ['failed', /^Cyberpunk-2077_.*\.csv was not saved$/],
  ] as const) {
    test(`an export says what came of it, and not before: ${came}`, async ({ page }) => {
      const calls = await stubHost(page, { saved: came });

      await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
      await page.goto('/analysis');
      await page.getByRole('button', { name: 'Export', exact: true }).click();
      await page.getByRole('menuitem', { name: 'Run as CSV' }).click();
      await expect.poll(async () => (await calls()).at(-1)).toBe('saved "Cyberpunk-2077"');

      const status = page.locator('cx-export-menu .status');

      await expect(status).toHaveText('');
      await page.waitForTimeout(700);
      await expect(status).toHaveText('');
      await page.waitForTimeout(1000);
      await expect(status).toHaveText(words);
    });
  }

  test('the window comes back where it was, unless the user does not want that', async ({ page }, testInfo) => {
    const calls = await stubHost(page);
    const service = await openSettings(page, '/settings/appearance');
    const remember = page.getByRole('switch', { name: 'Remember size and position' });

    await expect(remember).toBeChecked();
    await expect.poll(async () => (await calls()).at(-1)).toBe('setLayout "full" true');
    await look(page, testInfo, 'host-appearance');

    await remember.click();
    await expect(remember).not.toBeChecked();
    expect(service.patches).toEqual([{ window: { rememberPlacement: false } }]);
    await expect.poll(async () => (await calls()).at(-1)).toBe('setLayout "full" false');
  });

  test('a service that is gone can be started again', async ({ page }, testInfo) => {
    const calls = await stubHost(page);

    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await page.goto('/analysis');
    await expect(page.getByText('Service connected')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Start', exact: true })).toHaveCount(0);

    await page.route('**/api/health', (route) => route.abort());
    await expect(page.getByText('Service offline')).toBeVisible({ timeout: 10_000 });
    await look(page, testInfo, 'host-offline');
    await page.getByRole('button', { name: 'Start', exact: true }).click();
    expect((await calls()).at(-1)).toBe('retry');
  });

  for (const ends of [true, false]) {
    test(`"Exit" ends the service and the window${ends ? '' : ', also one that does not answer'}`, async ({ page }, testInfo) => {
      const calls = await stubHost(page);
      const asked: string[] = [];

      await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
      await page.route('**/api/app/shutdown', (route) => {
        asked.push(route.request().method());

        return ends ? route.fulfill({ status: 202 }) : route.abort();
      });
      await page.goto('/analysis');
      await page.getByRole('button', { name: /^(App mode|Mode)/ }).click();
      await look(page, testInfo, `host-exit-${ends}`);
      await page.getByRole('menuitem', { name: 'Exit CapFrameX' }).click();

      await expect.poll(async () => (await calls()).at(-1)).toBe('close');
      expect(asked).toEqual(['POST']);
    });
  }

  test('a browser tab offers none of it', async ({ page }) => {
    await openSettings(page, '/settings/paths');
    await expect(page.getByRole('textbox', { name: 'Capture folder' })).toBeVisible();
    await expect(page.getByRole('button', { name: /Browse|Open folder/ })).toHaveCount(0);

    await page.goto('/settings/appearance');
    await expect(page.getByRole('switch', { name: 'Adapt to the desktop' })).toBeVisible();
    await expect(page.getByRole('switch', { name: 'Remember size and position' })).toHaveCount(0);
  });
});
