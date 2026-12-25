import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { EARLIER, advance, finish, importFixture, stubImport } from './import-stub';
import { NARROW } from './narrow';
import { answerCapabilities, nameStartMode } from './shell-stub';
import { StubOptions, stubService } from './stub-service';
import { WelcomeFixture, stubWelcome, welcomeFixture } from './welcome-stub';

/**
 * The first start of CapFrameX 2.0: two questions, once.
 *
 * What becomes of the answers in the service - who counts as new, what an import does - is in the service's own tests.
 */

const COMPACT = { width: 420, height: 640 };
const SMALLEST = { width: 480, height: 640 };

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

interface Start {
  stub?: StubOptions;
  welcome?: WelcomeFixture;
  imports?: ReturnType<typeof importFixture>;
  mode?: string;
  url?: string;
}

/**
 * What there is to import, as the service says it while the first start is not answered: "offered", so that the list does not ask
 * the same beside the page.
 */
const found = (options: Parameters<typeof importFixture>[0] = {}) => importFixture({ offered: true, ...options });

/** A start against a service in that state. */
async function start(page: Page, { stub = {}, welcome = welcomeFixture(), imports = found(), mode, url = '/' }: Start = {}) {
  await stubService(page, stub);
  await answerCapabilities(page);
  await stubWelcome(page, welcome, stub);
  await stubImport(page, imports);

  if (mode) {
    await nameStartMode(page, mode);
  }

  await page.goto(url);

  return { welcome, imports, dialog: page.getByRole('dialog', { name: 'Welcome to CapFrameX' }) };
}

test.describe('the first start', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('asks how to open and what to do with the captures of 1.x, with Full and "yes" chosen', async ({ page }) => {
    const { dialog, imports, welcome } = await start(page);

    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole('radio', { name: 'Full' })).toBeChecked();
    await expect(dialog.getByRole('radio', { name: 'Full' })).toBeFocused();
    await expect(dialog.getByRole('radio', { name: 'Capture' })).toHaveAccessibleDescription('A compact window for capturing, as FrameView and FRAPS have.');
    await expect(dialog).toContainText('You can change this at any time in Settings, Appearance.');

    await expect(dialog.getByRole('listitem')).toHaveText([/Documents\\CapFrameX\\Captures\s*306 captures · 483 MB/, /D:\\Benchmarks\s*12 captures · 19 MB/]);
    await expect(dialog.getByRole('radio', { name: 'Yes, into the database' })).toBeChecked();
    await expect(dialog.getByRole('radio', { name: 'Yes, into the database' })).toHaveAccessibleDescription(/Takes about 167 MB there. Your files stay as they are/);
    await expect(dialog.getByRole('radio', { name: 'Not now' })).toHaveAccessibleDescription(/You can do it later in Settings, Paths and storage/);
    await expect(dialog.getByRole('button', { name: 'Import and start' })).toBeEnabled();

    // The list under the page does not ask as well, and nothing has been told to the service.
    await expect(page.locator('cx-record-library .offer')).toHaveCount(0);
    expect([welcome.patches, imports.starts]).toEqual([[], []]);
  });

  test('"Import and start" remembers the answers, names no folder and shows how far it is', async ({ page }) => {
    const { dialog, imports, welcome } = await start(page);

    await dialog.getByRole('button', { name: 'Import and start' }).click();

    // Not marked as asked about the import: that is the service's to do, once it is through.
    await expect.poll(() => welcome.patches).toEqual([{ welcome: { answered: true }, window: { mode: 'full' } }]);
    await expect.poll(() => imports.starts).toEqual([{}]);

    const progress = page.getByRole('dialog', { name: 'Your captures' });

    await expect(progress.getByRole('progressbar', { name: 'Import' })).toHaveAttribute('aria-valuemax', '318');
    await expect(progress.getByRole('button', { name: 'Continue in the background' })).toBeFocused();

    advance(imports, 120);
    await expect(progress).toContainText('120 of 318');
    await expect(progress.getByRole('progressbar')).toHaveAttribute('aria-valuetext', '120 of 318');

    finish(imports);
    await expect(progress.getByRole('status')).toContainText('Import finished');
    await expect(progress.getByRole('status')).toContainText('312 imported · 4 in the database already · 2 failed');
    await expect(progress.getByRole('list', { name: 'Files that could not be imported' }).getByRole('listitem')).toHaveText([
      /notes.json\s*The file is no capture, or it is damaged./,
      /CapFrameX-Cyberpunk2077.exe-2025-03-14T201512.json\s*The file is empty./,
    ]);

    await progress.getByRole('button', { name: 'Done' }).click();
    await expect(progress).toBeHidden();
    expect(imports.calls).toEqual(['dismiss']);
  });

  test('the import goes on in the background, and the list shows it', async ({ page }) => {
    const { dialog, imports } = await start(page);

    await dialog.getByRole('button', { name: 'Import and start' }).click();
    await page.getByRole('button', { name: 'Continue in the background' }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);

    const list = page.locator('cx-record-library').getByRole('region', { name: 'Import' });

    advance(imports, 200);
    await expect(list).toContainText('200 of 318');

    finish(imports);
    await expect(list).toContainText('Import finished');
    await expect(list).toContainText('notes.json: The file is no capture, or it is damaged.');
    await list.getByRole('button', { name: 'Close' }).click();
    await expect(list).toHaveCount(0);
  });

  test('the import can be stopped, and says what became of it', async ({ page }) => {
    const { dialog, imports } = await start(page);

    await dialog.getByRole('button', { name: 'Import and start' }).click();
    await expect(page.getByRole('dialog')).toContainText('0 of 318');
    advance(imports, 40);
    await expect(page.getByRole('dialog')).toContainText('40 of 318');
    await page.getByRole('button', { name: 'Stop the import' }).click();

    await expect(page.getByRole('dialog').getByRole('status')).toContainText('Import stopped');
    await expect(page.getByRole('dialog').getByRole('status')).toContainText('What was imported stays.');
    expect(imports.calls).toEqual(['cancel']);
  });

  test('"Not now" imports nothing and says so to the service', async ({ page }) => {
    const { dialog, imports, welcome } = await start(page);

    await dialog.getByRole('radio', { name: 'Not now' }).check();
    await dialog.getByRole('button', { name: 'Start', exact: true }).click();

    await expect(dialog).toBeHidden();
    expect(welcome.patches).toEqual([{ welcome: { answered: true }, window: { mode: 'full' }, import: { offered: true } }]);
    expect(imports.starts).toEqual([]);
  });

  for (const [how, skip] of [
    ['"Skip"', (page: Page) => page.getByRole('button', { name: 'Skip' }).click()],
    ['Escape', (page: Page) => page.keyboard.press('Escape')],
  ] as const) {
    test(`${how} leaves everything as it is and is not asked again`, async ({ page }) => {
      const { dialog, imports, welcome } = await start(page);

      await dialog.getByRole('radio', { name: 'Overlay' }).check();
      await skip(page);

      await expect(dialog).toBeHidden();
      expect(welcome.patches).toEqual([{ welcome: { answered: true }, import: { offered: true } }]);
      expect(imports.starts).toEqual([]);
      await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'full');

      await page.reload();
      await expect(page.locator('cx-record-card').first()).toBeVisible();
      await expect(page.getByRole('dialog')).toHaveCount(0);
    });
  }

  test('a click beside the page is no answer', async ({ page }) => {
    const { dialog, welcome } = await start(page);

    await expect(dialog).toBeVisible();
    await page.mouse.click(20, 400);

    await expect(dialog).toBeVisible();
    expect(welcome.patches).toEqual([]);
  });

  test('a compact mode turns the window into it, and the import goes on there', async ({ page }) => {
    const { dialog, imports, welcome } = await start(page);

    await dialog.getByRole('radio', { name: 'Capture' }).check();
    await dialog.getByRole('button', { name: 'Import and start' }).click();

    await expect(page).toHaveURL(/\/capture$/);
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
    expect(welcome.patches[0]).toMatchObject({ window: { mode: 'capture' } });
    await expect(page.getByRole('dialog')).toContainText('0 of 318');

    advance(imports, 10);
    await expect(page.getByRole('dialog')).toContainText('10 of 318');
  });

  test('a window started in a mode keeps it, and the answer counts from the next start', async ({ page }) => {
    await page.setViewportSize(COMPACT);
    const { dialog, welcome } = await start(page, { mode: 'capture', imports: found({ sources: [] }) });

    await expect(page).toHaveURL(/\/capture$/);
    await expect(dialog.getByRole('radio', { name: 'Full' })).toBeChecked();
    await expect(dialog).toContainText('This window was started in the Capture mode and stays in it.');
    await dialog.getByRole('button', { name: 'Start', exact: true }).click();

    await expect(dialog).toBeHidden();
    expect(welcome.patches[0]).toMatchObject({ window: { mode: 'full' } });
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
    await expect(page).toHaveURL(/\/capture$/);
  });

  test('where no captures are found there is one question', async ({ page }) => {
    const { dialog } = await start(page, { stub: { desktop: { desktop: 'gnome' } }, imports: found({ sources: [] }) });

    await expect(dialog).toContainText('One question before you start.');
    await expect(dialog.getByRole('radio')).toHaveCount(3);
    await expect(dialog.getByRole('button', { name: 'Start', exact: true })).toBeEnabled();
  });

  test('captures nobody knows an earlier version of are not said to be from one', async ({ page }) => {
    const { dialog } = await start(page, {
      stub: { desktop: { desktop: 'kde' } },
      imports: found({ sources: [{ ...EARLIER[0], path: '/home/player/.local/share/capframex/Captures', origin: 'Capture folder' }] }),
    });

    await expect(dialog.getByRole('group', { name: 'Take over the captures that are there?' })).toBeVisible();
  });

  test('a drive without room for them is no "yes"', async ({ page }) => {
    const { dialog } = await start(page, { imports: found({ freeBytes: 100_000_000 }) });

    await expect(dialog.getByRole('radio', { name: 'Yes, into the database' })).toBeDisabled();
    await expect(dialog.getByRole('radio', { name: 'Not now' })).toBeChecked();
    await expect(dialog).toContainText('They need about 167 MB, and only 95 MB are free on its drive.');
    await expect(dialog.getByRole('button', { name: 'Start', exact: true })).toBeEnabled();
  });

  test('waits with "Start" until the service has said what there is', async ({ page }) => {
    let release: () => void = () => undefined;
    const imports = found({ hold: new Promise((resolve) => (release = resolve)) });
    const { dialog } = await start(page, { imports });

    await expect(dialog.getByRole('status')).toContainText('Looking for captures');
    await expect(dialog.getByRole('button', { name: 'Start', exact: true })).toBeDisabled();

    release();
    await expect(dialog.getByRole('button', { name: 'Import and start' })).toBeEnabled();
  });

  test('a service that takes no answer is said so, and the page stays', async ({ page }) => {
    const { dialog, imports, welcome } = await start(page);

    welcome.refusal = { title: 'The settings were not changed.', detail: 'The disk is full.' };
    await dialog.getByRole('button', { name: 'Import and start' }).click();

    await expect(dialog.getByRole('alert')).toHaveText('The settings were not changed. The disk is full.');
    expect(imports.starts).toEqual([]);

    welcome.refusal = null;
    await dialog.getByRole('button', { name: 'Import and start' }).click();
    await expect.poll(() => imports.starts).toEqual([{}]);
  });

  test('an answer in one window closes the page in the other', async ({ page, context }) => {
    const welcome = welcomeFixture();
    const imports = found();
    const other = await context.newPage();
    const first = await start(page, { welcome, imports });
    const second = await start(other, { welcome, imports, mode: 'capture' });

    await expect(second.dialog).toBeVisible();
    await first.dialog.getByRole('radio', { name: 'Not now' }).check();
    await first.dialog.getByRole('button', { name: 'Start', exact: true }).click();
    await expect(first.dialog).toBeHidden();

    // The service tells the other window that the settings have changed. The stub's event stream has nothing in it, so this does.
    await other.route('**/api/events*', (route) =>
      route.fulfill({
        contentType: 'text/event-stream',
        body: `event: settings.changed\ndata: ${JSON.stringify({ type: 'settings.changed', version: 1, sequence: 1, timestamp: '', payload: {} })}\n\n`,
      }),
    );
    await expect(second.dialog).toBeHidden({ timeout: 20_000 });
  });

  for (const [who, answered] of [
    ['who has answered', true],
    ['whose service does not know the page', undefined],
  ] as const) {
    test(`nobody is asked ${who}`, async ({ page }) => {
      const welcome = welcomeFixture();
      welcome.settings.welcome = answered === undefined ? undefined : { answered };
      await start(page, { welcome, imports: found() });

      await expect(page.locator('cx-record-card').first()).toBeVisible();
      await expect(page.getByRole('dialog')).toHaveCount(0);
    });
  }

  test('works with the keyboard alone', async ({ page }) => {
    const { dialog, imports, welcome } = await start(page);

    await expect(dialog.getByRole('radio', { name: 'Full' })).toBeFocused();
    await page.keyboard.press('ArrowRight');
    await expect(dialog.getByRole('radio', { name: 'Capture' })).toBeChecked();
    await page.keyboard.press('ArrowRight');
    await expect(dialog.getByRole('radio', { name: 'Overlay' })).toBeChecked();
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('radio', { name: 'Yes, into the database' })).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await expect(dialog.getByRole('radio', { name: 'Not now' })).toBeChecked();

    // Round: out of the dialog leads no way but its buttons.
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('button', { name: 'Skip' })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('button', { name: 'Start', exact: true })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('radio', { name: 'Overlay' })).toBeFocused();

    // Enter in a form is its button.
    await page.keyboard.press('Enter');
    await expect(dialog).toBeHidden();
    expect(welcome.patches[0]).toMatchObject({ window: { mode: 'overlay' }, import: { offered: true } });
    expect(imports.starts).toEqual([]);
  });

  for (const desktop of ['windows', 'gnome', 'kde'] as const) {
    for (const theme of ['light', 'dark'] as const) {
      test(`${desktop}, ${theme}: every state fits every window`, async ({ page }, testInfo) => {
        const stub: StubOptions = { desktop: { desktop, titleBar: desktop === 'kde' ? 'system' : 'custom' }, theme };

        for (const [size, viewport, mode] of [
          ['full', { width: 1280, height: 800 }, undefined],
          ['1024x640', NARROW, undefined],
          ['compact', COMPACT, 'capture'],
          ['compact-overlay', SMALLEST, 'overlay'],
        ] as const) {
          await page.setViewportSize(viewport);
          const { dialog, imports } = await start(page, { stub, mode, welcome: welcomeFixture(), imports: found() });

          await expect(dialog.getByRole('button', { name: 'Import and start' })).toBeEnabled();
          await fits(page);
          await expect(dialog.getByText('Not now'), 'the "no" is in sight').toBeInViewport({ ratio: 1 });
          await expectNoViolations(page, testInfo, `${size}-questions`);
          await picture(page, testInfo, `${desktop}-${theme}-${size}-1-questions`);

          await dialog.getByRole('button', { name: 'Import and start' }).click();
          await expect(page.getByRole('dialog')).toContainText('0 of 318');
          advance(imports, 120);
          await expect(page.getByRole('dialog')).toContainText('120 of 318');
          await fits(page);
          await picture(page, testInfo, `${desktop}-${theme}-${size}-2-importing`);

          finish(imports);
          await expect(page.getByRole('dialog')).toContainText('Import finished');
          await fits(page);
          await expectNoViolations(page, testInfo, `${size}-finished`);
          await picture(page, testInfo, `${desktop}-${theme}-${size}-3-finished`);
          await page.unrouteAll({ behavior: 'ignoreErrors' });
        }
      });
    }
  }
});

/** The whole dialog is in the window, its buttons are, and nothing in it is cut off or scrolls sideways. */
async function fits(page: Page): Promise<void> {
  const viewport = page.viewportSize()!;
  const pane = (await page.getByRole('dialog').boundingBox())!;

  expect(pane.x).toBeGreaterThanOrEqual(0);
  expect(pane.y).toBeGreaterThanOrEqual(0);
  expect(pane.x + pane.width).toBeLessThanOrEqual(viewport.width);
  expect(pane.y + pane.height).toBeLessThanOrEqual(viewport.height);

  for (const button of await page.getByRole('dialog').locator('footer button').all()) {
    await expect(button).toBeInViewport({ ratio: 1 });
    expect(await button.evaluate((element) => element.scrollWidth - element.clientWidth), await button.innerText()).toBeLessThanOrEqual(0);
  }

  const cut = await page.getByRole('dialog').evaluate((dialog) =>
    Array.from(dialog.querySelectorAll<HTMLElement>('.cx-dialog-body, .cx-dialog-body *, .cx-dialog-header *'))
      .filter((element) => element.scrollWidth > element.clientWidth + 1 && getComputedStyle(element).display !== 'inline')
      .map((element) => `${element.className}: ${element.textContent?.trim().slice(0, 60)}`),
  );

  expect(cut, 'wider than their box').toEqual([]);
}
