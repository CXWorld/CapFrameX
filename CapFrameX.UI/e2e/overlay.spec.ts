import { Page, expect, test } from '@playwright/test';
import { readFileSync } from 'node:fs';

import { expectNoViolations } from './axe';
import { LOOKS, NARROW, expectAbove, expectNoSidewaysScroll, expectWhole, nameOf, stubOptionsOf } from './narrow';
import { OverlayStubOptions, stubOverlay } from './overlay-stub';
import { stubService } from './stub-service';

/**
 * The overlay view against a stubbed service: the designs, the moving preview, the overlay in the
 * game, its size and place, and a machine that has no overlay.
 */

test.use({ viewport: { width: 1280, height: 800 } });

async function open(page: Page, options: OverlayStubOptions = {}) {
  await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' }, theme: options.theme });

  const fixture = await stubOverlay(page, options);

  await page.goto('/overlay');
  await expect(page.locator('cx-overlay-list .entry').first()).toBeVisible();

  return fixture;
}

/** What a service with a Radeon says of a design made beside a GeForce. */
const FOREIGN = {
  changed: true,
  devices: [
    { name: 'NVIDIA GeForce RTX 5090', target: 'AMD Radeon RX 9070 XT', reason: null },
    { name: 'Samsung SSD 990 PRO', target: null, reason: 'This PC does not have it.' },
  ],
  missing: [
    { tile: 'LIMIT', reading: 'GPU Power Limit', reason: 'This PC has no such device.' },
    { tile: '', reading: 'Temperature', reason: 'This PC has no such device.' },
    { tile: 'UPSCALER', reading: 'Upscaler', reason: 'This version of CapFrameX does not read it.' },
  ],
};

const heading = (page: Page) => page.locator('cx-page-header h1');
const status = (page: Page) => page.locator('cx-overlay-status');
const entry = (page: Page, name: string) => page.locator('cx-overlay-list .open', { hasText: name });
const margin = (page: Page, of: 'side' | 'top or bottom') => page.getByRole('spinbutton', { name: `Distance from the ${of} in pixels` });

/** The previews of the moving picture: the ones with a moment, which the list's pictures have not. */
const moments = (previews: Record<string, unknown>[]) => previews.filter((preview) => preview['time'] !== undefined);

test.describe('the designs', () => {
  test("the user's come first, and a click looks at one without touching the game", async ({ page }) => {
    const overlay = await open(page, { profiles: ['My thermals'] });

    await expect(heading(page)).toHaveText('My thermals');
    await expect(page.locator('.sub')).toContainText('Saved 1 Dec 2026');

    await entry(page, 'Capture Session').click();
    await expect(heading(page)).toHaveText('Capture Session');
    await expect(page.locator('.sub')).toHaveText('Shipped with CapFrameX');
    await expect(entry(page, 'Capture Session')).toHaveAttribute('aria-current', 'true');
    expect(overlay.commands).toEqual([]);

    await page.getByRole('searchbox', { name: 'Search overlays' }).fill('strip');
    await expect(page.locator('cx-overlay-list .entry')).toHaveCount(1);
    await expect(page.locator('cx-overlay-list')).toContainText('None matches.');
  });

  test('the list asks for the pictures of the rows in sight', async ({ page }) => {
    const overlay = await open(page);
    const pictures = () => new Set(overlay.previews.filter((preview) => preview['width'] === 136).map((preview) => preview['profileId']));

    await expect(page.locator('cx-overlay-thumb img').first()).toBeVisible();
    await expect.poll(() => pictures().size).toBeGreaterThan(5);
    expect(pictures().has('Design-14')).toBe(false);

    await entry(page, 'Shipped design 14').scrollIntoViewIfNeeded();
    await expect.poll(() => pictures().has('Design-14')).toBe(true);
  });

  test('a shipped design is copied, the copy renamed, duplicated and deleted', async ({ page }) => {
    await open(page, { profiles: ['Taken'] });
    await entry(page, 'Capture Session').click();
    await page.getByRole('button', { name: 'Copy to my overlays' }).click();

    const name = page.getByRole('textbox', { name: 'Name of the copy' });

    await expect(name).toHaveValue('Capture Session');

    // What the service refuses is said under the field, and the dialog stays.
    await name.fill('Taken');
    await page.getByRole('button', { name: 'Copy', exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText('There is already a profile named Taken.');
    await name.fill('Benchmarks');
    await page.keyboard.press('Enter');

    await expect(heading(page)).toHaveText('Benchmarks');
    await expect(entry(page, 'Benchmarks')).toBeVisible();

    await page.getByRole('button', { name: 'More for this overlay' }).click();
    await page.getByRole('menuitem', { name: 'Rename…' }).click();

    // The menu gives the focus back to its button, and the dialog has it all the same.
    await expect(page.getByRole('textbox', { name: 'Name of the overlay' })).toBeFocused();
    await page.getByRole('textbox', { name: 'Name of the overlay' }).fill('Runs');
    await page.keyboard.press('Enter');
    await expect(heading(page)).toHaveText('Runs');

    await entry(page, 'Runs').click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Duplicate…' }).click();
    await expect(name).toHaveValue('Runs (copy)');
    await page.keyboard.press('Enter');
    await expect(heading(page)).toHaveText('Runs (copy)');

    await page.getByRole('button', { name: 'More for this overlay' }).click();
    await page.getByRole('menuitem', { name: 'Delete…' }).click();
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await expect(entry(page, 'Runs (copy)')).toHaveCount(0);
    await expect(heading(page)).toHaveText('Taken');
  });

  test('a design goes out to a file and comes in from one', async ({ page }) => {
    await open(page, { profiles: ['DUOLINE: mine'] });

    const saved = page.waitForEvent('download');

    await page.getByRole('button', { name: 'Export' }).click();

    const file = await saved;

    expect(file.suggestedFilename()).toBe('DUOLINE- mine.json');

    const design = JSON.parse(readFileSync(await file.path(), 'utf8')) as { name: string };

    expect(design.name).toBe('DUOLINE: mine');

    const chosen = page.waitForEvent('filechooser');

    await page.getByRole('button', { name: 'Import a design file' }).click();
    await (await chosen).setFiles({
      name: 'theirs.json',
      mimeType: 'application/json',
      buffer: Buffer.from(JSON.stringify({ ...design, name: 'Theirs' })),
    });
    await expect(heading(page)).toHaveText('Theirs');

    await page
      .locator('cx-overlay-list input[type=file]')
      .setInputFiles({ name: 'notes.txt', mimeType: 'text/plain', buffer: Buffer.from('no design') });
    await expect(page.getByRole('alert')).toHaveText('notes.txt is not an overlay design.');
  });

  test('a design of another PC says what it reads here before it is imported', async ({ page }, testInfo) => {
    const overlay = await open(page, { import: FOREIGN });
    const take = async () => {
      const chosen = page.waitForEvent('filechooser');

      await page.getByRole('button', { name: 'Import a design file' }).click();
      await (await chosen).setFiles({ name: 'theirs.json', mimeType: 'application/json', buffer: Buffer.from('{"version":1,"name":"Theirs"}') });
    };

    await take();

    const dialog = page.getByRole('dialog', { name: 'Import Theirs' });

    await expect(dialog.getByRole('region', { name: 'What it reads here' }).getByRole('listitem')).toHaveText([
      /NVIDIA GeForce RTX 5090\s*becomes\s*AMD Radeon RX 9070 XT/,
      /Samsung SSD 990 PRO\s*This PC does not have it\./,
    ]);
    await expect(dialog.getByRole('region', { name: 'What stays empty' }).getByRole('listitem')).toHaveText(['LIMIT: GPU Power Limit', 'Temperature', 'Upscaler']);
    await expectNoViolations(page, testInfo, 'overlay-import');

    // Nothing has been saved by looking at it, nor by leaving it.
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Import a design file' })).toBeFocused();
    expect(overlay.created).toEqual([]);

    await take();
    await expect(dialog.getByRole('button', { name: 'Import for this PC' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(heading(page)).toHaveText('Theirs');
    expect(overlay.created.at(-1)).toMatchObject({ fit: true });

    // The second one has a name that is taken, which the stub refuses where the service would number it.
    await take();
    await dialog.getByRole('button', { name: 'Import as it is' }).click();
    await expect(dialog.getByRole('alert')).toHaveText('There is already a profile named Theirs.');
    expect(overlay.created.at(-1)).toMatchObject({ fit: false });
  });

  test('a design that only misses something here is imported as it is, and says what', async ({ page }) => {
    await open(page, { import: { missing: [{ tile: 'Upscaler', reading: 'Upscaler', reason: 'This version of CapFrameX does not read it.' }] } });
    await page
      .locator('cx-overlay-list input[type=file]')
      .setInputFiles({ name: 'theirs.json', mimeType: 'application/json', buffer: Buffer.from('{"version":1,"name":"Theirs"}') });

    const dialog = page.getByRole('dialog', { name: 'Import Theirs' });

    await expect(dialog).toContainText('This PC does not have everything this design shows.');
    await expect(dialog.getByRole('button')).toHaveText(['Cancel', 'Import']);
  });
});

test.describe('the preview', () => {
  test('moves, stops when it is paused, and shows the stress values', async ({ page }) => {
    const overlay = await open(page);
    const canvas = page.getByRole('img', { name: 'Preview of Capture Session with sample readings' });

    await expect.poll(() => moments(overlay.previews).length).toBeGreaterThan(4);

    const times = moments(overlay.previews).map((preview) => Number(preview['time']));

    expect(times).toEqual([...times].sort((a, b) => a - b));
    expect(times.at(-1)).toBeGreaterThan(0.2);
    expect(await canvas.evaluate((element: HTMLCanvasElement) => element.width)).toBeGreaterThan(100);

    await page.getByRole('button', { name: 'Pause the preview' }).click();
    await page.waitForTimeout(300);

    const stopped = moments(overlay.previews).length;

    await page.waitForTimeout(500);
    expect(moments(overlay.previews).length).toBe(stopped);

    // Paused, one picture shows the other readings.
    await page.getByRole('radio', { name: 'Stress' }).click();
    await expect.poll(() => moments(overlay.previews).length).toBe(stopped + 1);
    expect(moments(overlay.previews).at(-1)!['stress']).toBe(true);

    await page.getByRole('button', { name: 'Play the preview' }).click();
    await expect.poll(() => moments(overlay.previews).length).toBeGreaterThan(stopped + 3);
  });

  test('shows what this PC reads, and says whose frames they are', async ({ page }) => {
    const overlay = await open(page, { game: 'Größe.exe' });
    const stage = page.locator('cx-overlay-stage');

    await page.getByRole('radio', { name: 'This PC' }).click();
    await expect(page.getByRole('img', { name: 'Preview of Capture Session with the readings of this PC' })).toBeVisible();
    await expect(stage).toContainText('With the frames of Größe.exe');

    const live = overlay.previews.filter((preview) => preview['live']);

    expect(live.length).toBeGreaterThan(0);
    expect(live.every((preview) => preview['time'] === undefined && preview['stress'] === undefined)).toBe(true);

    await page.getByRole('radio', { name: 'Sample' }).click();
    await expect(stage).not.toContainText('With the frames');
  });

  test('says that no game runs where what this PC reads has no frames', async ({ page }, testInfo) => {
    await open(page);
    await page.getByRole('radio', { name: 'This PC' }).click();
    await expect(page.locator('cx-overlay-stage')).toContainText('No game is running: its values stay empty');
    await expectNoViolations(page, testInfo, 'overlay-live');
  });

  test('does not move by itself for somebody who wants less motion', async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'reduce' });

    const overlay = await open(page);

    await expect(page.getByRole('button', { name: 'Play the preview' })).toBeVisible();
    await expect.poll(() => moments(overlay.previews).length).toBeGreaterThan(0);
    await page.waitForTimeout(300);

    const drawn = moments(overlay.previews).length;

    await page.waitForTimeout(500);
    expect(moments(overlay.previews).length).toBe(drawn);
    expect(moments(overlay.previews).every((preview) => preview['time'] === 0)).toBe(true);
  });

  test('is drawn whole, and says how much smaller than in the game', async ({ page }) => {
    await open(page);

    const size = page.locator('cx-overlay-stage .size');
    const canvas = page.locator('cx-overlay-stage canvas');
    const box = (await page.locator('cx-overlay-stage .box').boundingBox())!;

    await expect(size).toHaveText(/^360 × 680 px, shown at \d\d %$/);
    await expect.poll(async () => (await canvas.boundingBox())!.height).toBeGreaterThan(box.height - 40);

    const drawn = (await canvas.boundingBox())!;

    expect(drawn.height).toBeLessThanOrEqual(box.height - 30);
    expect(drawn.width / drawn.height).toBeCloseTo(360 / 680, 2);

    // Half the size fits at its own size: a pixel of the picture is one of the display.
    await page.getByRole('slider', { name: 'Size in percent' }).fill('50');
    await expect(size).toHaveText('180 × 340 px');
    await expect.poll(async () => (await canvas.boundingBox())!.width).toBeCloseTo(180, 0);
  });

  test('comes back with a service that was away', async ({ page }) => {
    await open(page);
    await expect(page.locator('cx-overlay-stage .size')).not.toBeEmpty();
    await page.route('**/api/overlay/preview**', (route) => route.abort());
    await expect(page.locator('cx-overlay-stage .problem')).toHaveText('The CapFrameX service is not answering.');
    await page.unroute('**/api/overlay/preview**');
    await expect(page.locator('cx-overlay-stage .problem')).toHaveCount(0, { timeout: 8000 });
  });

  test('a service that draws none says why, and the rest of the view works', async ({ page }) => {
    const overlay = await open(page, { noPreview: 'The overlay renderer (cfx_osd_core.dll) is missing.' });

    await expect(page.locator('cx-overlay-stage')).toContainText('The overlay renderer (cfx_osd_core.dll) is missing.');
    await page.getByRole('button', { name: 'Show in game' }).click();
    await expect(status(page)).toContainText('Drawing');
    expect(overlay.previews).toEqual([]);
  });
});

test.describe('the overlay in the game', () => {
  test('is shown, hidden and switched off, and the view says what became of it', async ({ page }) => {
    const overlay = await open(page, { profiles: ['Mine'] });

    await expect(status(page)).toHaveText('No overlay is active');
    await expect(page.getByRole('button', { name: 'Switch off' })).toHaveCount(0);
    await page.getByRole('button', { name: 'Show in game' }).click();

    for (const said of ['Drawing', 'vkcube', 'Vulkan layer', '2560 × 1440']) {
      await expect(status(page)).toContainText(said);
    }

    await expect(entry(page, 'Mine')).toContainText('Active');

    // Another design is looked at; the one in the game is named and leads back.
    await entry(page, 'Capture Session').click();
    await expect(page.getByRole('button', { name: 'Show in game' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Hide in game' })).toBeVisible();
    await status(page).getByRole('button', { name: 'Mine' }).click();
    await expect(heading(page)).toHaveText('Mine');

    await page.getByRole('button', { name: 'Hide in game' }).click();
    await expect(status(page)).toContainText('Hidden');
    await expect(entry(page, 'Mine')).toContainText('Active, hidden');
    await page.getByRole('button', { name: 'Show in game' }).click();
    await expect(status(page)).toContainText('Drawing');
    await page.getByRole('button', { name: 'Switch off' }).click();
    await expect(status(page)).toHaveText('No overlay is active');

    expect(overlay.commands).toEqual([
      { profileId: 'profile-1', visible: true },
      { visible: false },
      { visible: true },
      { profileId: '' },
    ]);
  });

  test('follows what the service announces', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });

    const overlay = await stubOverlay(page, {
      state: { profileId: 'Capture-Session', visible: true, state: 'waiting', detail: 'No game is presenting.' },
    });
    const payload = { ...overlay.state, state: 'failed', detail: 'The driver refuses the overlay.', targetProcessName: 'game.exe' };
    let streams = 0;

    // One event, a moment after the view has read the state; the stream that comes after it stays silent.
    await page.route('**/api/events**', async (route) => {
      if (++streams === 1) {
        await page.waitForTimeout(1200);

        const event = JSON.stringify({ type: 'overlay.stateChanged', version: 1, sequence: 1, timestamp: '', payload });

        await route.fulfill({ status: 200, contentType: 'text/event-stream', body: `id: 1\nevent: overlay.stateChanged\ndata: ${event}\n\n` });
      }
    });

    await page.goto('/overlay');
    await expect(status(page)).toContainText('Waiting for a game');
    await expect(status(page)).toContainText('Cannot draw');
    await expect(status(page)).toContainText('The driver refuses the overlay.');
  });

  test("a refusal is said in the service's words", async ({ page }) => {
    const overlay = await open(page);

    overlay.refuse = 'The design is larger than the overlay takes.';
    await page.getByRole('button', { name: 'Show in game' }).click();
    await expect(page.getByRole('alert')).toHaveText('The design is larger than the overlay takes.');
    await expect(status(page)).toHaveText('No overlay is active');
  });

  test('the values nothing reads are named, and the preview keeps to the window', async ({ page }) => {
    const unboundKeys = Array.from({ length: 24 }, (_, index) => `vramChipTemp${index + 1}`);

    await open(page, { state: { profileId: 'Capture-Session', visible: true, state: 'drawing', unboundKeys } });
    await expect(page.getByRole('region', { name: 'Without a reading' })).toContainText('vramChipTemp24');

    const stage = (await page.locator('cx-overlay-stage').boundingBox())!;

    expect(stage.y + stage.height).toBeLessThanOrEqual(800);
    expect(await page.locator('cx-workspace').evaluate((element) => element.scrollHeight - element.clientHeight)).toBe(0);

    // They are the active design's; another one looked at has none.
    await entry(page, 'Performance Strip').click();
    await expect(page.getByRole('region', { name: 'Without a reading' })).toHaveCount(0);
  });

  test('a machine without one says why, and has the designs all the same', async ({ page }) => {
    const reason = 'The overlay of CapFrameX 1.x has not been moved to this service yet.';

    await open(page, { unavailable: reason });
    await expect(page.locator('cx-rail').getByRole('link', { name: 'Overlay' })).not.toHaveAttribute('aria-disabled');
    await expect(status(page)).toContainText('Not available on this PC');
    await expect(status(page)).toContainText(reason);
    await expect(page.getByRole('button', { name: 'Show in game' })).toBeDisabled();

    // The prompt has the focus right behind the click: a key that comes next is not the button's any more.
    const copy = page.getByRole('button', { name: 'Copy to my overlays' });

    expect(
      await copy.evaluate(async (button: HTMLElement) => {
        button.focus();
        button.click();
        await Promise.resolve();

        return document.activeElement?.closest('cx-name-dialog') !== null;
      }),
    ).toBe(true);
    await page.keyboard.press('Escape');
    await copy.click();
    await page.keyboard.press('Enter');
    await expect(page.locator('.sub')).toContainText('Saved');
    await expect(page.locator('cx-name-dialog')).toHaveCount(0);
  });
});

test.describe('size and position', () => {
  /** Where the design lies on the small screen, in the pixels of the picture it stands for. */
  async function placed(page: Page, width = 1920): Promise<{ x: number; y: number; width: number; height: number } | null> {
    const screen = await page.locator('cx-overlay-placement .screen').boundingBox();
    const design = await page.locator('cx-overlay-placement .screen img').boundingBox({ timeout: 2000 });

    if (!screen || !design) {
      return null;
    }

    const scale = width / screen.width;

    return {
      x: (design.x - screen.x) * scale,
      y: (design.y - screen.y) * scale,
      width: design.width * scale,
      height: design.height * scale,
    };
  }

  /** To the pixel of a screen that is seven times smaller. */
  async function expectPlaced(page: Page, expected: Record<string, number>, width = 1920): Promise<void> {
    await expect(async () => {
      const at = await placed(page, width);

      for (const [side, value] of Object.entries(expected)) {
        expect(Math.abs(at![side as keyof NonNullable<typeof at>] - value), `${side}: ${JSON.stringify(at)}`).toBeLessThan(4);
      }
    }).toPass({ timeout: 5000 });
  }

  test('are sent as they are changed, and the small screen shows what they come to', async ({ page }) => {
    const overlay = await open(page);

    await expectPlaced(page, { x: 30, y: 30, width: 360, height: 680 });

    await page.getByRole('radio', { name: 'Bottom right' }).click();
    await expectPlaced(page, { x: 1530, y: 370, width: 360, height: 680 });

    await margin(page, 'side').fill('100');
    await page.keyboard.press('Enter');
    await expectPlaced(page, { x: 1460 });

    await page.getByRole('slider', { name: 'Size in percent' }).fill('150');
    await expectPlaced(page, { x: 1280, width: 540 });

    // On a 4K picture it keeps its pixels, or its share of the screen.
    await page.getByRole('radio', { name: '4K' }).click();
    await expectPlaced(page, { x: 3200, width: 540 }, 3840);
    await page.getByRole('switch', { name: 'Scale with resolution' }).click();
    await expectPlaced(page, { x: 2560, width: 1080 }, 3840);

    await page.getByRole('switch', { name: 'Hide while capturing' }).click();
    await expect.poll(() => overlay.patches).toEqual([
      { overlay: { anchor: 'bottomRight' } },
      { overlay: { marginX: 100 } },
      { overlay: { zoomPercent: 150 } },
      { overlay: { scaleWithResolution: true } },
      { capture: { hideOverlayWhileCapturing: false } },
    ]);
  });

  test('a design that spans the screen lies between the margins at its own edge', async ({ page }) => {
    await open(page);
    await entry(page, 'Performance Strip').click();
    await expectPlaced(page, { x: 30, y: 733, width: 1860, height: 317 });
    await page.getByRole('radio', { name: '4K' }).click();
    await expectPlaced(page, { x: 30, y: 1800, width: 3780, height: 330 }, 3840);
  });

  test('the corners are one stop for the keyboard, and the arrows choose', async ({ page }) => {
    await open(page);
    await page.getByRole('radio', { name: 'Top left' }).focus();
    await page.keyboard.press('ArrowRight');
    await expect(page.getByRole('radio', { name: 'Top centre' })).toBeFocused();
    await expect(page.getByRole('radio', { name: 'Top centre' })).toHaveAttribute('aria-checked', 'true');
    await page.keyboard.press('Tab');
    await expect(margin(page, 'side')).toBeFocused();
  });

  test('a value the service refuses goes back', async ({ page }) => {
    const overlay = await open(page);

    overlay.refuse = 'marginY has to be between 0 and 2000.';
    await margin(page, 'top or bottom').fill('5000');
    await page.keyboard.press('Enter');
    await expect(margin(page, 'top or bottom')).toHaveValue('30');

    // No number at all is not sent.
    await margin(page, 'top or bottom').fill('');
    await page.keyboard.press('Enter');
    await expect(margin(page, 'top or bottom')).toHaveValue('30');
    expect(overlay.patches).toHaveLength(1);
  });

  test("the game's own resolution is offered while the overlay is in one", async ({ page }) => {
    await open(page, { state: { profileId: 'Capture-Session', visible: true, state: 'drawing', width: 3440, height: 1440 } });
    await expect(page.getByRole('radio', { name: 'Game', exact: true })).toHaveAttribute('aria-checked', 'true');

    const screen = (await page.locator('cx-overlay-placement .screen').boundingBox())!;

    expect(screen.width / screen.height).toBeCloseTo(3440 / 1440, 1);
  });
});

test.describe('where it is drawn', () => {
  const windows = {
    deliveries: ['inGame', 'hookFree', 'off'],
    displays: [
      { id: '\\\\.\\DISPLAY1', name: 'DISPLAY1', width: 1920, height: 1200, primary: true },
      { id: '\\\\.\\DISPLAY2', name: 'DISPLAY2', width: 3840, height: 2160, primary: false },
    ],
  };
  const ways = (page: Page) => page.getByRole('radiogroup', { name: 'Where the overlay is drawn' });
  const display = (page: Page) => page.getByRole('combobox', { name: 'Display for the window' });

  test('is one of the ways the service has, with a display for the window', async ({ page }) => {
    const overlay = await open(page, { ways: windows });

    await expect(ways(page).getByRole('radio')).toHaveText(['In the game', 'Window above', 'Off']);
    await expect(ways(page).getByRole('radio', { name: 'In the game' })).toHaveAttribute('aria-checked', 'true');
    await expect(page.locator('cx-overlay-way p')).toContainText('get the window instead');

    await ways(page).getByRole('radio', { name: 'Window above' }).click();
    await expect(ways(page).getByRole('radio', { name: 'Window above' })).toHaveAttribute('aria-checked', 'true');
    await expect(page.locator('cx-overlay-way p')).toContainText('Nothing of CapFrameX goes into the game');

    await expect(display(page).getByRole('option')).toHaveText(['The one the game is on', 'DISPLAY1 - 1920 × 1200 (primary)', 'DISPLAY2 - 3840 × 2160']);
    await display(page).selectOption({ label: 'DISPLAY2 - 3840 × 2160' });
    await expect.poll(() => overlay.placement['display']).toBe('\\\\.\\DISPLAY2');

    // What the service refuses goes back.
    overlay.refuse = 'No.';
    await display(page).selectOption({ index: 0 });
    await expect(display(page)).toHaveValue('\\\\.\\DISPLAY2');
    await display(page).selectOption({ index: 0 });
    await expect.poll(() => overlay.placement['display']).toBeNull();

    expect(overlay.patches).toEqual([
      { overlay: { delivery: 'hookFree' } },
      { overlay: { display: '\\\\.\\DISPLAY2' } },
      { overlay: { display: '' } },
      { overlay: { display: '' } },
    ]);
  });

  test('by RTSS it is rows of text, and so is the preview', async ({ page }) => {
    const overlay = await open(page, {
      ways: { ...windows, deliveries: ['inGame', 'hookFree', 'rtss', 'off'] },
      state: { profileId: 'Capture-Session', profileName: 'Capture Session', visible: true, state: 'unreachable', deliveryPath: 'rtss', detail: 'RTSS is running, but not in this game.' },
    });

    await expect(ways(page).getByRole('radio')).toHaveText(['In the game', 'Window above', 'RTSS', 'Off']);
    await expectWhole(ways(page));
    await expect(page.locator('cx-overlay-status')).toContainText('RTSS is running, but not in this game.');
    await expect.poll(() => overlay.previews.length).toBeGreaterThan(1);
    expect(overlay.previews.some((preview) => 'rows' in preview)).toBe(false);

    await ways(page).getByRole('radio', { name: 'RTSS' }).click();
    await expect(page.locator('cx-overlay-way p')).toContainText('rows of text, like the preview');
    await expect(display(page)).toHaveCount(0); // RTSS draws in the game
    await expect(page.getByRole('img', { name: /^Preview of .* as rows of text/ })).toBeVisible();
    await expect(page.locator('cx-overlay-stage .size')).toHaveText('In the game as large as the font of RTSS');

    // The large picture and the small screen; the list goes on showing the designs.
    overlay.previews.length = 0;
    await expect.poll(() => overlay.previews.filter((preview) => preview['rows'] === true).length).toBeGreaterThan(1);

    await ways(page).getByRole('radio', { name: 'In the game' }).click();
    await expect(page.getByRole('img', { name: /^Preview of .* as rows of text/ })).toHaveCount(0);
    overlay.previews.length = 0;
    await expect.poll(() => overlay.previews.length).toBeGreaterThan(1);
    expect(overlay.previews.at(-1)).not.toHaveProperty('rows');
  });

  test('switched off, the active design stays, and nothing can be shown', async ({ page }) => {
    await open(page, {
      ways: windows,
      state: { profileId: 'Capture-Session', profileName: 'Capture Session', visible: true, state: 'off', detail: 'The overlay is switched off in its settings.' },
    });
    await ways(page).getByRole('radio', { name: 'Off' }).click();

    await expect(page.locator('cx-overlay-status')).toContainText('Switched off');
    await expect(page.locator('cx-overlay-status')).toContainText('The overlay is switched off in its settings.');
    await expect(page.getByRole('button', { name: 'Hide in game' })).toBeDisabled();
    await expect(display(page)).toHaveCount(0);

    await ways(page).getByRole('radio', { name: 'In the game' }).click();
    await expect(page.getByRole('button', { name: 'Hide in game' })).toBeEnabled();
  });

  test('offers no window where there is none, and a display that is gone as such', async ({ page }) => {
    await open(page);
    await expect(ways(page).getByRole('radio')).toHaveText(['In the game', 'Off']);
    await expect(page.locator('cx-overlay-way p')).toHaveText('The game draws it.');
    await expect(display(page)).toHaveCount(0);

    const overlay = await open(page, { ways: { ...windows, displays: windows.displays.slice(0, 1) } });
    await expect(display(page)).toHaveCount(0); // nothing to choose from
    overlay.placement['display'] = '\\\\.\\DISPLAY3';
    await page.reload();
    await expect(display(page).getByRole('option', { selected: true })).toHaveText('DISPLAY3 - not connected');
  });

  test('is not there where the service has no overlay', async ({ page }) => {
    await open(page, { unavailable: 'This service cannot show an overlay yet.' });
    await expect(page.locator('cx-overlay-placement')).toBeVisible();
    await expect(page.locator('cx-overlay-way')).toHaveCount(0);
  });
});

test.describe('the layout', () => {
  for (const look of LOOKS) {
    test(`fits the smallest window (${nameOf(look)})`, async ({ page }, testInfo) => {
      await page.setViewportSize(NARROW);

      const options = stubOptionsOf(look);

      await stubService(page, options);
      await stubOverlay(page, {
        profiles: ['My own overlay with a rather long name for a list'],
        theme: options.theme,
        state: {
          profileId: 'Capture-Session',
          profileName: 'Capture Session',
          visible: true,
          state: 'drawing',
          targetProcessName: 'Cyberpunk2077.exe',
          deliveryPath: 'vulkanLayer',
          width: 2560,
          height: 1440,
          unboundKeys: ['vramChipTemp1'],
        },
      });
      await page.goto('/overlay');
      await expect(page.locator('cx-overlay-placement .screen img')).toBeVisible();

      await expectNoSidewaysScroll(page);
      await expectAbove(page.locator('cx-overlay-stage'), page.locator('.side'));
      await expectWhole(page.locator('cx-workspace .cx-button'));
      await expectWhole(page.locator('cx-overlay-stage .size'));
      await page.screenshot({ path: testInfo.outputPath('narrow.png') });
      await expectNoViolations(page, testInfo, `overlay-narrow-${look.desktop}-${look.theme}`);
    });

    test(`holds at the size it is drawn for (${nameOf(look)})`, async ({ page }, testInfo) => {
      const options = stubOptionsOf(look);

      await stubService(page, options);
      await stubOverlay(page, { profiles: ['Mine'], theme: options.theme });
      await page.goto('/overlay');
      await expect(page.locator('cx-overlay-placement .screen img')).toBeVisible();

      // Beside each other, and the preview whole within the window.
      const stage = (await page.locator('cx-overlay-stage').boundingBox())!;
      const side = (await page.locator('.side').boundingBox())!;

      expect(side.x).toBeGreaterThanOrEqual(stage.x + stage.width);
      expect(stage.y + stage.height).toBeLessThanOrEqual(800);
      await expectNoSidewaysScroll(page);
      await page.screenshot({ path: testInfo.outputPath('full.png') });
      await expectNoViolations(page, testInfo, `overlay-${look.desktop}-${look.theme}`);
    });
  }

  test("a compact window has the designs and the overlay's switch, and asks for no moving preview", async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 480, height: 640 });
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });

    const overlay = await stubOverlay(page);

    await page.goto('/overlay?cx-mode=overlay');
    await entry(page, 'Performance Strip').click();
    await page.getByRole('button', { name: 'Show in game' }).click();
    await expect(status(page)).toContainText('Drawing');
    await expect(entry(page, 'Performance Strip')).toContainText('Active');
    expect(overlay.commands).toEqual([{ profileId: 'Performance-Strip', visible: true }]);
    expect(moments(overlay.previews)).toEqual([]);
    await expectNoSidewaysScroll(page);
    await expectNoViolations(page, testInfo, 'overlay-compact');
  });
});
