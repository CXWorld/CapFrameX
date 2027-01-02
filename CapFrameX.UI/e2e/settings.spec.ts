import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { EARLIER, advance, finish, importFixture, stubImport } from './import-stub';
import { stubLibrary } from './library-stub';
import { LOOKS, Look, expectNoSidewaysScroll, nameOf, stubOptionsOf } from './narrow';
import {
  ABOUT,
  CAPTURE_DEFAULTS,
  EVERYTHING,
  SECTION_DEFAULTS,
  SettingsSections,
  answerAutostart,
  answerCapabilities,
  answerSettingsPages,
  answerSettingsSections,
} from './shell-stub';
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

/** Opens a page of a service that keeps the views' sections, which `shell-stub.ts` then answers and records. */
async function openSections(
  page: Page,
  path: string,
  options: Parameters<typeof answerSettingsSections>[1] = {},
  look: Look = LOOKS[0],
): Promise<SettingsSections> {
  await stubService(page, stubOptionsOf(look));
  await answerCapabilities(page);
  await answerSettingsPages(page);

  const service = await answerSettingsSections(page, { ...options, theme: look.theme });

  await page.goto(path);

  return service;
}

test.describe('settings', () => {
  test('the categories are the list, Appearance opens first, and only pages with settings are listed', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await open(page, '/settings');

    await expect(page).toHaveURL(/\/settings\/appearance$/);
    await expect(page).toHaveTitle('Settings — CapFrameX');

    const categories = page.getByRole('navigation', { name: 'Settings categories' }).getByRole('link');

    await expect(categories).toHaveText([
      'Appearance',
      'Capture',
      'Analysis',
      'Aggregation',
      'Report',
      'Sensors',
      'Paths and storage',
      'AI access',
      'Updates',
      'About',
    ]);
    await expect(categories.first()).toHaveAttribute('aria-current', 'page');
    await expect(page.locator('cx-page-header h1')).toHaveText('Appearance');

    // The list is a context list: its edge can be dragged like the record library's.
    await expect(page.getByRole('separator', { name: 'Width of the list' })).toBeVisible();

    // Its foot names the configuration folder.
    await expect(page.locator('cx-settings-categories footer')).toContainText(ABOUT.paths.configurationDirectory);

    await categories.nth(2).click();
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

  for (const look of LOOKS) {
    test(`AI access is off, and its token is hidden until asked for (${nameOf(look)})`, async ({ page }, testInfo) => {
      await page.addInitScript(() => {
        const copied: string[] = [];

        Object.assign(window, { copied });
        Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: (text: string) => Promise.resolve(void copied.push(text)) } });
      });

      const service = await openSections(page, '/settings/mcp', {}, look);
      const view = page.locator('cx-mcp-page');

      // At the service the window talks to, which is this page's own server here.
      const address = new URL('/mcp', page.url()).href;
      const access = page.getByRole('switch', { name: 'Let AI assistants use CapFrameX' });

      await expect(access).toHaveAttribute('aria-checked', 'false');
      await expect(view.locator('code')).toHaveCount(0);
      await picture(page, testInfo, 'mcp-off');

      await access.click();
      await expect(view.locator('code')).toHaveCount(3);
      await expect(view.locator('code').first()).toHaveText(address);
      await expect(view).not.toContainText('a'.repeat(64));
      await expectNoSidewaysScroll(page);
      await expectNoViolations(page, testInfo, `AI access ${nameOf(look)}`);
      await picture(page, testInfo, 'mcp-on');

      // The command has the token only on the clipboard.
      await page.getByRole('button', { name: 'Copy the command' }).click();
      await expect(view).toContainText('Command copied');
      await expect(view).not.toContainText('a'.repeat(64));
      expect(await page.evaluate(() => (window as unknown as { copied: string[] }).copied)).toEqual([
        `claude mcp add -s user capframex --transport http ${address} --header "Authorization: Bearer ${'a'.repeat(64)}"`,
      ]);

      await page.getByRole('button', { name: 'Show the access token' }).click();
      await expect(view).toContainText('a'.repeat(64));
      await expectNoSidewaysScroll(page);
      await picture(page, testInfo, 'mcp-token');

      await page.getByRole('button', { name: 'New token' }).click();
      await expect(view).toContainText('b'.repeat(64));
      expect(service.patches).toEqual([{ mcp: { enabled: true } }, { mcp: { renewToken: true } }]);
    });
  }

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

  test('starting with the system is asked of the system, and a refusal puts the switch back', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' }, theme: 'dark' });
    await answerCapabilities(page);
    await answerSettingsPages(page);

    const asked = await answerAutostart(page, { enabled: false, available: true, reason: null });

    await page.goto('/settings/appearance');

    const start = page.getByRole('switch', { name: 'Start with the system' });

    await expect(start).toHaveAttribute('aria-checked', 'false');
    await start.click();
    await expect(start).toHaveAttribute('aria-checked', 'true');
    await expect.poll(() => asked).toEqual([{ enabled: true }]);
    await picture(page, testInfo, 'autostart-on');

    // The Task Scheduler says no: the reason is in the status bar, and the switch shows what is.
    await answerAutostart(page, { enabled: true, available: true, reason: null }, 'The Windows Task Scheduler refused: Access is denied.');
    await start.click();
    await expect(page.locator('cx-status-bar')).toContainText('The start with the system was not changed.');
    await expect(start).toHaveAttribute('aria-checked', 'true');
  });

  test('where the system cannot start it, the switch is off and the reason stands beside it', async ({ page }, testInfo) => {
    const reason =
      'Windows can only start CapFrameX by itself from a folder that takes administrator rights to change, such as one in Program Files. ' +
      "Otherwise any program could take its place and run as administrator. Here, PC\\Player can change 'C:\\Users\\Player\\Downloads\\CapFrameX-2.0-portable'.";

    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' }, theme: 'dark' });
    await answerCapabilities(page);
    await answerSettingsPages(page);
    await answerAutostart(page, { enabled: false, available: false, reason });
    await page.goto('/settings/appearance');

    const start = page.getByRole('switch', { name: 'Start with the system' });

    await expect(start).toBeDisabled();
    await expect(page.locator('cx-appearance-page')).toContainText(reason);
    await expectNoSidewaysScroll(page);
    await expectNoViolations(page, testInfo, 'autostart unavailable');
    await picture(page, testInfo, 'autostart-unavailable');

    // One that is on for whatever reason can always be switched off.
    await answerAutostart(page, { enabled: true, available: false, reason });
    await page.reload();
    await expect(start).toBeEnabled();
  });

  test('a service from before says nothing about starting, and neither does the page', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' }, theme: 'dark' });
    await answerCapabilities(page);
    await answerSettingsPages(page);
    await page.route('**/api/app/autostart', (route) => route.fulfill({ status: 404 }));
    await page.goto('/settings/appearance');

    await expect(page.getByRole('switch', { name: 'Adapt to the desktop' })).toBeVisible();
    await expect(page.getByText('System integration')).toHaveCount(0);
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

  test('a decimal comma is a decimal point, typed or put in at once', async ({ page }) => {
    await open(page, '/settings/analysis');

    const field = page.getByRole('spinbutton', { name: 'Stuttering factor' });
    const sent = () =>
      page.waitForRequest((request) => request.url().endsWith('/api/settings') && request.method() === 'PATCH').then((request) => request.postDataJSON());

    // As with a German keyboard. The number field of an English browser drops the comma by itself, and 3,5 was 35.
    await field.click();
    await field.press('Control+a');
    let patch = sent();
    await page.keyboard.type('3,5');
    await field.press('Tab');
    expect(await patch).toEqual({ analysis: { stutteringFactor: 3.5 } });

    // What is selected makes way for it, as for anything typed, and the caret stays behind it.
    await field.click();
    await field.press('Control+a');
    patch = sent();
    await page.keyboard.insertText('4,2');
    await page.keyboard.type('5');
    await field.press('Tab');
    expect(await patch).toEqual({ analysis: { stutteringFactor: 4.25 } });

    // A text is a text.
    const search = page.getByRole('searchbox', { name: 'Search settings' });
    await search.click();
    await page.keyboard.type('a,b');
    await expect(search).toHaveValue('a,b');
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

  test('Capture holds what the capture view does not show, and a change is one patch of its section', async ({ page }) => {
    const service = await openSections(page, '/settings/capture');

    await expect(page.locator('cx-page-header h1')).toHaveText('Capture');
    await expect(page.getByRole('textbox', { name: 'Capture hotkey' })).toHaveValue('F11');
    await expect(page.getByRole('textbox', { name: 'Reset history hotkey' })).toHaveValue('Alt+R');

    const runs = page.getByRole('spinbutton', { name: 'Runs of a history' });

    await expect(runs).toHaveValue('3');
    await runs.fill('5');
    await runs.press('Tab');
    await expect.poll(() => service.patches).toEqual([{ capture: { historyRuns: 5 } }]);

    // The metrics a run is measured by: the frame time ones without the average, and none.
    const third = page.getByRole('combobox', { name: 'Third metric of the run history' });

    await expect(third.locator('option')).toHaveText(['None', 'P5', 'P1', 'P0.2', '1% low']);
    await expect(third).toHaveValue('p0dot2');
    await third.selectOption('p5');
    await expect.poll(() => service.patches.at(-1)).toEqual({ capture: { thirdMetric: 'p5' } });

    // What the outliers are measured on is named by the metrics chosen, so it follows the choice.
    await expect(page.getByRole('radiogroup', { name: 'Outliers of the run history are measured on' }).getByRole('radio')).toHaveText([
      'Average',
      'P1',
      'P5',
    ]);

    await page.getByRole('radio', { name: 'Mark only' }).click();
    await expect.poll(() => service.patches.at(-1)).toEqual({ capture: { outlierHandling: 'ignore' } });
    await expect(page.getByRole('radio', { name: 'Mark only' })).toHaveAttribute('aria-checked', 'true');

    // Saving the aggregated record alone means something only while the runs are aggregated.
    const only = page.getByRole('switch', { name: 'Save the aggregated record only' });

    await expect(only).toBeDisabled();
    await page.getByRole('switch', { name: 'Aggregate the runs' }).click();
    await expect.poll(() => service.patches.at(-1)).toEqual({ capture: { aggregate: true } });
    await expect(only).toBeEnabled();
  });

  test('the list of ignored programs is kept up to date, and nothing is suggested unless the user wants it', async ({ page }) => {
    const service = await openSections(page, '/settings/capture');
    const update = page.getByRole('switch', { name: 'Keep the list of ignored programs up to date' });
    const suggest = page.getByRole('switch', { name: 'Suggest my changes to the list' });

    await expect(update).toBeChecked();
    await expect(suggest).not.toBeChecked();

    await suggest.click();
    await expect(suggest).toBeChecked();
    await update.click();
    await expect(update).not.toBeChecked();
    expect(service.patches).toEqual([{ capture: { suggestIgnored: true } }, { capture: { updateIgnoreList: false } }]);
  });

  test('where the game gets a hotkey too, the hotkey field says so in the service\'s words', async ({ page }) => {
    const note = 'The game gets the key as well. Pick one it does nothing with: many games switch to a window or back with F11.';

    await openSections(page, '/settings/capture');
    await expect(page.getByText('A key, with Ctrl, Alt or Shift in front if wanted: F11, Ctrl+F11.')).toBeVisible();

    await stubService(page, stubOptionsOf(LOOKS[0]));
    await answerCapabilities(page, [...EVERYTHING, { id: 'hotkeys.reachTheGame', state: 'available', reason: note }]);
    await answerSettingsPages(page);
    await answerSettingsSections(page, { theme: LOOKS[0].theme });
    await page.goto('/settings/capture');
    await expect(page.getByText(note)).toBeVisible();
    await expect(page.getByText('A key, with Ctrl, Alt or Shift in front if wanted: F11, Ctrl+F11.')).toHaveCount(0);
  });

  test('a hotkey the service refuses goes back to what it was, with the reason', async ({ page }) => {
    const service = await openSections(page, '/settings/capture', { refuse: "'Blub' is not a hotkey." });
    const hotkey = page.getByRole('textbox', { name: 'Capture hotkey' });

    await hotkey.fill('Blub');
    await hotkey.press('Enter');

    await expect.poll(() => service.patches).toEqual([{ capture: { hotkey: 'Blub' } }]);
    await expect(hotkey).toHaveValue('F11');
    await expect(page.locator('cx-status-bar')).toContainText('The settings were not changed.');
  });

  test('"Reset this page" on Capture sends the whole section as a fresh installation has it', async ({ page }) => {
    const service = await openSections(page, '/settings/capture', {
      sections: { capture: { ...CAPTURE_DEFAULTS, historyRuns: 7, hotkey: 'Ctrl+F10', aggregate: true } },
    });

    await expect(page.getByRole('spinbutton', { name: 'Runs of a history' })).toHaveValue('7');
    await page.getByRole('button', { name: 'Reset this page' }).click();

    await expect.poll(() => service.patches).toEqual([{ capture: CAPTURE_DEFAULTS }]);
    await expect(page.getByRole('spinbutton', { name: 'Runs of a history' })).toHaveValue('3');
    await expect(page.getByRole('textbox', { name: 'Capture hotkey' })).toHaveValue('F11');
  });

  test('Sensors sets the interval, counts what captures log and puts the choice back', async ({ page }) => {
    const service = await openSections(page, '/settings/sensors', {
      sections: { sensors: { pollingIntervalMs: 250, logged: { 'gpu-0/fan': true, 'cpu-0/core-1': true } } },
    });
    const sensors = page.locator('cx-sensors-page');

    await expect(page.getByRole('radiogroup', { name: 'Polling interval' }).getByRole('radio')).toHaveText([
      '100 ms',
      '250 ms',
      '500 ms',
      '1 s',
      '2 s',
    ]);
    await expect(page.getByRole('radio', { name: '250 ms' })).toHaveAttribute('aria-checked', 'true');
    await expect(sensors).toContainText('5 of 5');
    await expect(sensors).toContainText('2 sensors');

    // The sensors themselves are chosen in the sensor view, on its Selection tab.
    await expect(page.getByRole('link', { name: 'Choose sensors' })).toHaveAttribute('href', '/sensor?tab=selection');

    await page.getByRole('radio', { name: '500 ms' }).click();
    await expect.poll(() => service.patches).toEqual([{ sensors: { pollingIntervalMs: 500 } }]);
    await expect(page.getByRole('radio', { name: '500 ms' })).toHaveAttribute('aria-checked', 'true');

    await page.getByRole('button', { name: 'Back to the defaults' }).click();
    await expect.poll(() => service.patches.at(-1)).toEqual({ sensors: { resetLogged: true } });
    await expect(sensors).toContainText('3 of 5');
    await expect(sensors).toContainText('None');
    await expect(page.getByRole('button', { name: 'Back to the defaults' })).toBeDisabled();
  });

  test('an interval that is none of the offered ones is shown as what is set', async ({ page }) => {
    await openSections(page, '/settings/sensors', { sections: { sensors: { pollingIntervalMs: 300, logged: {} } } });

    await expect(page.getByRole('radio', { name: '300 ms' })).toHaveAttribute('aria-checked', 'true');
    await expect(page.getByRole('radiogroup', { name: 'Polling interval' }).getByRole('radio')).toHaveCount(6);
  });

  test('Aggregation keeps the options of the aggregation view', async ({ page }) => {
    const service = await openSections(page, '/settings/aggregation');

    await page.getByRole('combobox', { name: 'Second metric of an aggregation' }).selectOption('p5');
    await expect.poll(() => service.patches).toEqual([{ aggregation: { secondMetric: 'p5' } }]);

    await page.getByRole('radiogroup', { name: 'Outliers of an aggregation are measured on' }).getByRole('radio', { name: 'Average' }).click();
    await expect.poll(() => service.patches.at(-1)).toEqual({ aggregation: { relatedMetric: 'average' } });

    await page.getByRole('combobox', { name: 'Outlier percentage of an aggregation' }).selectOption('5');
    await expect.poll(() => service.patches.at(-1)).toEqual({ aggregation: { outlierPercentage: 5 } });

    await page.getByRole('button', { name: 'Reset this page' }).click();
    await expect.poll(() => service.patches.at(-1)).toEqual({ aggregation: SECTION_DEFAULTS.aggregation });
    await expect(page.getByRole('combobox', { name: 'Second metric of an aggregation' })).toHaveValue('p1');
  });

  test('Report has its two switches and names the columns in their order', async ({ page }) => {
    const service = await openSections(page, '/settings/report', {
      sections: { report: { columns: ['max', 'average'], showAverageRow: false, usePmdValues: false } },
    });
    const columns = page.getByRole('list', { name: 'Columns of the report, in their order' }).getByRole('listitem');

    await expect(columns).toHaveText(['Game', 'Max', 'Average']);
    await expect(page.locator('cx-report-page')).toContainText('2 of 7 columns are shown after the game');
    await expect(page.getByRole('link', { name: 'Choose columns in the report' })).toHaveAttribute('href', '/report');

    await page.getByRole('switch', { name: 'Row of averages' }).click();
    await expect.poll(() => service.patches).toEqual([{ report: { showAverageRow: true } }]);
    await expect(page.getByRole('switch', { name: 'Row of averages' })).toHaveAttribute('aria-checked', 'true');

    await page.getByRole('button', { name: 'Back to the default columns' }).click();
    await expect.poll(() => service.patches.at(-1)).toEqual({ report: { resetColumns: true } });
    await expect(columns).toHaveText(['Game', 'Date', 'Time', 'Comment', 'Average', 'P1']);
  });

  test('a service without a section says so instead of showing an empty page', async ({ page }) => {
    // The shared stub's settings are those of a service from before the views kept theirs.
    await open(page, '/settings/capture');

    await expect(page.locator('cx-capture-page')).toContainText('This service has no capture settings.');
    await expect(page.getByRole('button', { name: 'Reset this page' })).toHaveCount(0);

    await page.getByRole('navigation', { name: 'Settings categories' }).getByRole('link', { name: 'Sensors' }).click();
    await expect(page.locator('cx-sensors-page')).toContainText('This service has no sensor settings.');
  });

  test('axe finds nothing on the pages of the views', async ({ page }, testInfo) => {
    await openSections(page, '/settings/capture');

    for (const category of ['capture', 'aggregation', 'report', 'sensors']) {
      await page.goto(`/settings/${category}`);
      await expect(page.locator(`cx-${category}-page cx-card`).first()).toBeVisible();
      await expectNoViolations(page, testInfo, `settings-${category}`);
    }
  });

  test('the Capture page fits a compact window', async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 420, height: 640 });
    await openSections(page, '/settings/capture?cx-mode=capture');

    await expect(page.getByRole('textbox', { name: 'Capture hotkey' })).toBeVisible();

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBe(0);

    await picture(page, testInfo, 'settings-capture-compact');
  });

  for (const category of ['capture', 'sensors', 'report', 'aggregation']) {
    for (const look of LOOKS) {
      test(`the ${category} page in the ${nameOf(look)} look: nothing is cut off`, async ({ page }, testInfo) => {
        await page.setViewportSize({ width: 1280, height: 800 });
        await openSections(page, `/settings/${category}`, {}, look);
        await expect(page.locator(`cx-${category}-page cx-card`).first()).toBeVisible();
        await expect(page.locator('html')).toHaveAttribute('data-cx-theme', look.theme);

        // Neither a card nor a row is wider than what it stands in: a control cut off at its
        // card's edge is how a look with wider controls or another font would show.
        const cut = await page.locator(`cx-${category}-page`).evaluate((host) =>
          [...host.querySelectorAll('cx-card, cx-setting-row, .columns, .actions')]
            .filter((element) => element.scrollWidth > element.clientWidth + 1)
            .map((element) => element.textContent?.trim().slice(0, 40)),
        );

        expect(cut).toEqual([]);
        await expectNoSidewaysScroll(page);
        await picture(page, testInfo, `settings-${category}-${look.desktop}-${look.theme}`);
      });
    }
  }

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

test.describe('settings: importing captures', () => {
  const PATHS = '/settings/paths';

  async function openPaths(page: Page, imports = importFixture(), look: Look = LOOKS[0]) {
    await stubService(page, stubOptionsOf(look));
    await answerCapabilities(page);
    await answerSettingsPages(page);
    await stubImport(page, imports);
    await page.goto(PATHS);

    return { imports, card: page.locator('cx-card', { hasText: 'Import' }).last() };
  }

  for (const look of LOOKS) {
    test(`${nameOf(look)}: what is only a file comes in at one click, with how far it is and what came of it`, async ({ page }, testInfo) => {
      await page.setViewportSize({ width: 1280, height: 800 });
      const { card, imports } = await openPaths(page, importFixture({ offered: true }), look);

      await expect(card.getByRole('listitem')).toHaveText([/Captures\s*CapFrameX 1.x captures · 306 captures · 483 MB/, /Benchmarks\s*CapFrameX 1.x observed folder · 12 captures · 19 MB/]);
      await picture(page, testInfo, `settings-paths-${look.desktop}-1-offer`);
      await card.getByRole('button', { name: 'Import 318 captures' }).click();

      await expect(card).toContainText('0 of 318');
      expect(imports.starts).toEqual([{}]);
      await expect(card.getByRole('button', { name: 'Import 318 captures' })).toBeDisabled();
      advance(imports, 200);
      await expect(card).toContainText('200 of 318');
      await picture(page, testInfo, `settings-paths-${look.desktop}-2-importing`);

      finish(imports);
      await expect(card.getByRole('status')).toContainText('312 imported · 4 in the database already · 2 failed');
      await expect(card.getByRole('list', { name: 'Files that could not be imported' }).getByRole('listitem')).toHaveCount(2);
      await expect(card).toContainText('CapFrameX knows of no other captures to import.');
      await expectNoSidewaysScroll(page);
      await expectNoViolations(page, testInfo, 'settings-paths');
      await picture(page, testInfo, `settings-paths-${look.desktop}-3-finished`);

      await card.getByRole('button', { name: 'Close' }).click();
      await expect(card.getByRole('status')).toHaveCount(0);
    });
  }

  test('a folder the user names is imported the same way, and stopped', async ({ page }) => {
    const { card, imports } = await openPaths(page, importFixture({ sources: [EARLIER[1]], offered: true }));

    await expect(card.getByRole('button', { name: 'Import folder' })).toBeDisabled();
    await card.getByRole('textbox', { name: 'Folder to import from' }).fill(' E:\\old captures ');
    await card.getByRole('button', { name: 'Import folder' }).click();

    await expect(card).toContainText('0 of 12');
    expect(imports.starts).toEqual([{ path: 'E:\\old captures' }]);
    await card.getByRole('button', { name: 'Stop' }).click();
    await expect(card.getByRole('status')).toContainText('Import stopped');
  });

  test('a folder that is not there is said so where it was typed', async ({ page }) => {
    const { card } = await openPaths(page);

    await page.route('**/api/records/import/run', (route) =>
      route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        body: JSON.stringify({ title: 'Nothing could be imported.', detail: "'E:\\old' does not exist.", status: 400 }),
      }),
    );
    await card.getByRole('textbox', { name: 'Folder to import from' }).fill('E:\\old');
    await card.getByRole('button', { name: 'Import folder' }).click();

    await expect(card.getByRole('alert')).toHaveText("Nothing could be imported. 'E:\\old' does not exist.");
  });

  test('captures get out again as files, and the page says what came of it', async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await openPaths(page, importFixture({ sources: [], offered: true }));
    const { exports } = await stubLibrary(page, 40);
    const card = page.locator('cx-card', { hasText: 'Export all captures' });

    const [archive] = await Promise.all([page.waitForEvent('download'), card.getByRole('button', { name: 'Export all captures…' }).click()]);

    expect([archive.suggestedFilename(), exports]).toEqual(['CapFrameX-captures-2026-12-25T160000.zip', ['all']]);
    await expect(card.getByRole('status')).toHaveText('Saved CapFrameX-captures-2026-12-25T160000.zip');
    await expectNoViolations(page, testInfo, 'settings-export');
    await picture(page, testInfo, 'settings-export');
  });

  test('more than the drive has room for is not offered', async ({ page }) => {
    const { card } = await openPaths(page, importFixture({ freeBytes: 100_000_000 }));

    await expect(card).toContainText('In the database they need about 167 MB, and only 95 MB are free on its drive.');
    await expect(card.getByRole('button', { name: 'Import 318 captures' })).toBeDisabled();
  });
});
