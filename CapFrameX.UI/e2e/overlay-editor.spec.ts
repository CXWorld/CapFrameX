import { Page, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { LOOKS, NARROW, expectNoSidewaysScroll, nameOf, stubOptionsOf } from './narrow';
import { OverlayEditorFixture, stubEditor } from './overlay-editor-stub';
import { OverlayStubOptions, stubOverlay } from './overlay-stub';
import { stubService } from './stub-service';

/**
 * The editor of an overlay design against a stubbed service: what a pointer, a key and a field ask for, and what the
 * page makes of the answers.
 */

test.use({ viewport: { width: 1280, height: 800 } });

async function open(page: Page, options: OverlayStubOptions = {}, look = stubOptionsOf(LOOKS[0])) {
  await stubService(page, look);

  const overlay = await stubOverlay(page, { profiles: ['My thermals'], theme: look.theme, ...options });
  const editor = await stubEditor(page);

  await page.goto('/overlay/edit/profile-1');
  await expect(page.locator('cx-tile-layer')).toBeVisible();

  return { overlay, editor };
}

const layer = (page: Page) => page.locator('cx-tile-layer');
const tile = (page: Page, name: string) => page.locator('cx-tile-list .open', { hasText: name });
const selected = (page: Page) => page.locator('cx-tile-list .entry.on .name');
const place = (page: Page) => page.locator('cx-tile-inspector .place input').evaluateAll((inputs) => inputs.map((input) => (input as HTMLInputElement).value));
const button = (page: Page, name: string | RegExp) => page.getByRole('button', { name, exact: true });

/** A point of the design, which is 400 x 300, on the screen. */
async function at(page: Page, x: number, y: number): Promise<[number, number]> {
  const box = (await layer(page).boundingBox())!;

  return [box.x + (x * box.width) / 400, box.y + (y * box.height) / 300];
}

async function drag(page: Page, from: [number, number], to: [number, number]) {
  await page.mouse.move(...(await at(page, ...from)));
  await page.mouse.down();
  await page.mouse.move(...(await at(page, ...to)), { steps: 5 });
}

test.describe('arranging', () => {
  test('a click selects, a drag moves, and the tile lands where its outline was', async ({ page }) => {
    const { editor, overlay } = await open(page);

    await expect(selected(page)).toHaveText('Frame rate');
    await page.mouse.click(...(await at(page, 300, 40)));
    await expect(selected(page)).toHaveText('Runs');
    expect(await place(page)).toEqual(['208', '0', '192', '80']);

    await drag(page, [100, 40], [123, 205]);
    await expect(page.locator('.landing')).toBeVisible();
    await expect(page.locator('.landing .hint')).toHaveText('24, 168');
    expect(editor.edits).toEqual([]);
    expect(editor.snaps.at(-1)).toMatchObject({ path: '0', gesture: 'move', free: false, copy: false });

    await page.mouse.up();
    await expect(page.locator('.landing')).toHaveCount(0);
    expect(editor.edits).toEqual([{ revision: 1, operations: [{ op: 'placeTile', path: '0', frame: { x: 24, y: 168, width: 200, height: 80 }, copy: false }], continues: false }]);
    expect(await place(page)).toEqual(['24', '168', '200', '80']);
    await expect(page.locator('.sub')).toContainText('Edits not saved yet');

    // The picture is the edited design's.
    await expect.poll(() => overlay.previews.some((preview) => preview['editorId'] === 'e1' && preview['profileId'] === undefined)).toBe(true);
  });

  test('a press without moving, and a tile put back, change nothing', async ({ page }) => {
    const { editor } = await open(page);

    await page.mouse.click(...(await at(page, 100, 40)));
    await drag(page, [100, 40], [102, 41]);
    await page.mouse.up();
    await drag(page, [100, 40], [200, 200]);
    await page.keyboard.press('Escape');
    await expect(page.locator('.landing')).toHaveCount(0);
    await page.mouse.up();
    await drag(page, [100, 40], [103, 43]);
    await page.mouse.move(...(await at(page, 100, 40)));
    await page.mouse.up();

    await expect(button(page, 'Undo')).toBeDisabled();
    expect(editor.edits).toEqual([]);
  });

  test('Ctrl leaves a copy and Alt places freely, also when the pointer rests', async ({ page }) => {
    const { editor } = await open(page);

    await drag(page, [100, 40], [100, 250]);
    await expect(page.locator('.guides line')).toHaveCount(2);
    await page.keyboard.down('Alt');
    await expect(page.locator('.guides line')).toHaveCount(0);
    await page.keyboard.up('Alt');
    await expect(page.locator('.guides line')).toHaveCount(2);
    await page.keyboard.down('Control');
    await expect.poll(() => editor.snaps.at(-1)?.['copy']).toBe(true);
    await page.mouse.up();
    await page.keyboard.up('Control');

    await expect(page.locator('cx-tile-list .entry')).toHaveCount(4);
    expect(editor.edits[0].operations[0]).toMatchObject({ op: 'placeTile', path: '0', copy: true });

    // "Snap to tiles" is the same as Alt, for good.
    await page.getByRole('switch', { name: 'Snap to tiles' }).click();
    await drag(page, [100, 40], [100, 200]);
    await expect.poll(() => editor.snaps.at(-1)?.['free']).toBe(true);
    await page.mouse.up();
  });

  test('the handles change width and height, but not the height that follows from the content', async ({ page }) => {
    const { editor } = await open(page);

    await drag(page, [200, 40], [263, 70]);
    await page.mouse.up();
    await expect.poll(() => place(page)).toEqual(['0', '0', '264', '80']);
    expect(editor.snaps.at(-1)).toMatchObject({ gesture: 'width' });

    await drag(page, [132, 80], [132, 95]);
    await page.mouse.up();
    await expect.poll(() => place(page)).toEqual(['0', '0', '264', '96']);

    await tile(page, 'Runs').click();
    await expect(page.locator('.handle')).toHaveCount(1);
    await expect(page.getByRole('spinbutton', { name: 'Height of Runs' })).toBeDisabled();
  });

  test('the arrow keys move by one or by a cell, and a series is one step', async ({ page }) => {
    const { editor } = await open(page);

    await layer(page).focus();

    for (let press = 0; press < 6; press++) {
      await page.keyboard.press('ArrowRight');
    }

    await expect.poll(() => place(page)).toEqual(['6', '0', '200', '80']);
    await page.keyboard.press('Shift+ArrowDown');
    await expect.poll(() => place(page)).toEqual(['6', '8', '200', '80']);
    expect(editor.edits[0].continues).toBe(false);
    expect(editor.edits.slice(1).every((edit) => edit.continues)).toBe(true);

    await page.keyboard.press('Control+z');
    await expect.poll(() => place(page)).toEqual(['0', '0', '200', '80']);
    await page.keyboard.press('Control+y');
    await expect.poll(() => place(page)).toEqual(['6', '8', '200', '80']);

    // Another tile is another step.
    await tile(page, 'Runs').click();
    await layer(page).focus();
    await page.keyboard.press('ArrowUp');
    await expect.poll(() => editor.edits.at(-1)?.continues).toBe(false);
  });
});

test.describe('the list and the fields', () => {
  test('a container is entered and left, and its tiles lie inside its padding', async ({ page }) => {
    const { editor } = await open(page);

    await page.mouse.dblclick(...(await at(page, 350, 200)));
    await expect(page.locator('cx-tile-list .name')).toHaveText(['GPU', 'CPU']);
    await expect(page.locator('.way')).toContainText('Hardware');

    // Both lie at 0 in the container, which is 10 further in: a click there finds them.
    await page.mouse.click(...(await at(page, 180, 130)));
    await expect(selected(page)).toHaveText('CPU');
    await drag(page, [180, 130], [212, 170]);
    await page.mouse.up();
    await expect.poll(() => editor.edits.at(-1)?.operations[0]).toMatchObject({ path: '1/1', frame: { x: 152, y: 40 } });

    await page.keyboard.press('Escape');
    await expect(selected(page)).toHaveText('Hardware');
    await button(page, 'Edit the tiles in Hardware').click();
    await button(page, 'Design').click();
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(3);

    await layer(page).focus();
    await tile(page, 'Hardware').click();
    await layer(page).focus();
    await page.keyboard.press('Enter');
    await expect(selected(page)).toHaveText('GPU');
  });

  test('tiles are ordered, copied and removed', async ({ page }) => {
    await open(page);

    const names = page.locator('cx-tile-list .name');

    await button(page, 'Bring forward').click();
    await expect(names).toHaveText(['Hardware', 'Frame rate', 'Runs']);
    await button(page, 'Send backward').click();
    await expect(names).toHaveText(['Frame rate', 'Hardware', 'Runs']);
    await expect(button(page, 'Send backward')).toBeDisabled();

    // With the pointer: the last row over the first one.
    const from = (await tile(page, 'Runs').boundingBox())!;
    const to = (await tile(page, 'Frame rate').boundingBox())!;

    await page.mouse.move(from.x + 60, from.y + 15);
    await page.mouse.down();
    await page.mouse.move(to.x + 60, to.y + 20, { steps: 8 });
    await page.mouse.move(to.x + 60, to.y + 4, { steps: 4 });
    await page.mouse.up();
    await expect(names).toHaveText(['Runs', 'Frame rate', 'Hardware']);

    await button(page, 'Duplicate').click();
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(4);
    await layer(page).focus();
    await page.keyboard.press('Delete');
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(3);
  });

  test('a field is sent when it is left, and what is refused goes back with the reason', async ({ page }) => {
    const { editor } = await open(page);
    const x = page.getByRole('spinbutton', { name: 'X of Frame rate' });

    await x.fill('16');
    expect(editor.edits).toEqual([]);
    await x.press('Enter');
    await expect.poll(() => editor.edits.at(-1)?.operations).toEqual([{ op: 'updateTile', path: '0', values: { x: 16 } }]);

    editor.refuse = { detail: 'Tile X must be between 0 and 200.', status: 422 };
    await x.fill('900');
    await x.press('Enter');
    await expect(page.getByRole('alert')).toHaveText('Tile X must be between 0 and 200.');
    await expect(x).toHaveValue('16');

    const label = page.getByRole('textbox', { name: 'Label', exact: true });

    await label.fill('FPS now');
    await label.press('Enter');
    await expect(selected(page)).toHaveText('FPS now');
    await expect(page.getByRole('alert')).toHaveCount(0);

    // Ctrl+Z in a field is the field's, and nothing is taken back.
    await label.press('Control+z');
    await expect(selected(page)).toHaveText('FPS now');

    await page.getByRole('switch', { name: 'Show grid' }).click();
    await expect(page.locator('cx-tile-layer .grid')).toHaveCount(0);
  });

  test('a locked tile stays where it is', async ({ page }) => {
    const { editor } = await open(page);

    await page.getByRole('switch', { name: 'Locked' }).click();
    await expect(page.locator('.handle')).toHaveCount(0);
    await drag(page, [100, 40], [200, 200]);
    await page.mouse.up();
    await expect(button(page, 'Remove')).toBeDisabled();
    expect(editor.snaps).toEqual([]);
    expect(editor.edits).toHaveLength(1);
  });
});

const last = (editor: OverlayEditorFixture) => editor.edits.at(-1)?.operations;
const update = (values: Record<string, unknown>, path = '0') => [{ op: 'updateTile', path, values }];

test.describe('what a tile shows', () => {
  const reads = (page: Page) => page.getByRole('button', { name: /^Reads:/ });
  const search = (page: Page) => page.getByRole('combobox', { name: 'Search: Reads', exact: true });

  test('a reading is found by its name and chosen with the keyboard', async ({ page }) => {
    const { editor } = await open(page);

    await expect(reads(page)).toHaveText('Frame rate');
    await reads(page).press('Enter');
    await expect(search(page)).toBeFocused();

    // The readings any PC has come first, the sensors of this one on demand.
    const list = page.getByRole('listbox', { name: 'Reads' });

    await expect(list.getByRole('option')).toHaveCount(5);
    await expect(list.getByRole('option', { selected: true })).toContainText('Frame rate');
    await button(page, 'All 2 sensors of this PC').click();
    await expect(list.getByRole('option')).toHaveCount(7);
    await expect(page.getByRole('group', { name: 'RTX 5080' }).getByRole('option')).toHaveCount(2);

    await search(page).fill('gpu °c');
    await expect(list.getByRole('option')).toHaveCount(3);
    await search(page).press('ArrowDown');
    await search(page).press('Enter');
    await expect(list).toHaveCount(0);
    await expect.poll(() => last(editor)).toEqual(update({ key: 'gpuHotSpot' }));
    await expect(reads(page)).toHaveText('GPU hot spot');
    await expect(page.getByRole('textbox', { name: 'Unit', exact: true })).toHaveValue('°C');
  });

  test('what this PC does not have is listed but not chosen, and Escape only closes the list', async ({ page }) => {
    const { editor } = await open(page);

    await page.mouse.dblclick(...(await at(page, 350, 200)));
    await reads(page).click();
    await expect(page.getByRole('option', { name: 'Display time' })).toHaveAttribute('aria-disabled', 'true');
    await page.getByRole('option', { name: 'Display time' }).click({ force: true });
    await expect(search(page)).toBeVisible();
    expect(editor.edits).toEqual([]);

    await search(page).press('Escape');
    await expect(search(page)).toHaveCount(0);
    await expect(selected(page)).toHaveText('GPU');

    await reads(page).click();
    await page.mouse.click(700, 700);
    await expect(search(page)).toHaveCount(0);
  });

  test('a second reading brings its unit and its fields, and goes with them', async ({ page }) => {
    const { editor } = await open(page);

    await page.getByText('Number and second reading').click();

    const second = page.getByRole('button', { name: /^Reads as well:/ });
    const separator = page.getByRole('textbox', { name: 'Between both' });

    await expect(second).toHaveText('None');
    await expect(separator).toHaveCount(0);
    await second.click();

    // Numbers only: a text has nothing to stand beside.
    await expect(page.getByRole('option', { name: 'GPU name, short' })).toHaveAttribute('aria-disabled', 'true');
    await page.getByRole('option', { name: 'GPU temperature' }).click();
    await expect.poll(() => last(editor)).toEqual(update({ secondaryKey: 'gpuTemp', secondaryUnit: '°C' }));

    // The section stays open, and an empty field shows what is drawn without it.
    await expect(separator).toHaveAttribute('placeholder', ' / ');
    await second.press('Enter');
    await expect(page.getByRole('listbox').getByRole('option', { selected: true })).toContainText('GPU temperature');

    // Over the text, the reading this PC does not have, and the first one.
    await page.keyboard.press('ArrowUp');
    await page.keyboard.press('ArrowUp');
    await page.keyboard.press('Enter');
    await expect.poll(() => last(editor)).toEqual(update({ secondaryKey: null }));
    await expect(separator).toHaveCount(0);
  });

  test('another kind has other fields, and a label that was a key becomes a name', async ({ page }) => {
    const { editor } = await open(page);
    const kind = page.getByRole('combobox', { name: 'Shown as' });

    // The answer to any edit brings what was put there behind the page's back.
    Object.assign(editor.design.tiles[0].fields, { label: 'fps', labelPosition: 'none', minimum: 0, maximum: 100 });
    await page.getByRole('combobox', { name: 'Decimals' }).selectOption('1');
    await expect.poll(() => last(editor)).toEqual(update({ digits: 1 }));
    await expect(page.getByRole('textbox', { name: 'Label', exact: true })).toHaveValue('Frame rate');
    await kind.selectOption('gauge');
    await expect.poll(() => last(editor)).toEqual(update({ label: 'Frame rate', kind: 'gauge' }));

    const thickness = page.getByRole('spinbutton', { name: 'Thickness' });

    await expect(thickness).toHaveAttribute('placeholder', '7');
    await thickness.fill('12');
    await thickness.press('Enter');
    await expect.poll(() => last(editor)).toEqual(update({ thickness: 12 }));
    await thickness.fill('');
    await thickness.press('Enter');
    await expect.poll(() => last(editor)).toEqual(update({ thickness: null }));

    // A range has no default to go back to: an emptied field takes its number again.
    const to = page.getByRole('spinbutton', { name: 'To', exact: true });

    await to.fill('');
    await to.press('Enter');
    await expect(to).toHaveValue('100');
    expect(last(editor)).toEqual(update({ thickness: null }));

    await page.getByRole('switch', { name: 'Show the number' }).click();
    await expect.poll(() => last(editor)).toEqual(update({ showValue: false }));
    await page.getByRole('switch', { name: 'Show the number' }).click();
    await expect.poll(() => last(editor)).toEqual(update({ showValue: null }));

    editor.refuse = { detail: 'A chart needs frame times.', status: 422 };
    await kind.selectOption('chart');
    await expect(page.getByRole('alert')).toHaveText('A chart needs frame times.');
    await expect(kind).toHaveValue('gauge');
  });

  test('Enter applies a text, and with Shift it begins a line', async ({ page }) => {
    const { editor } = await open(page);

    await page.getByRole('combobox', { name: 'Shown as' }).selectOption('text');

    const text = page.getByRole('textbox', { name: 'Text', exact: true });

    await text.fill('MY');
    await text.press('Shift+Enter');
    await text.pressSequentially('RIG');
    await text.press('Enter');
    await expect.poll(() => last(editor)).toEqual(update({ text: 'MY\nRIG' }));
  });

  test('while the service looks for the sensors everything else can be edited', async ({ page }) => {
    await stubService(page, stubOptionsOf(LOOKS[0]));
    await stubOverlay(page, { profiles: ['My thermals'] });

    const editor = await stubEditor(page);

    editor.sources = null;
    await page.goto('/overlay/edit/profile-1');
    await reads(page).click();
    await expect(page.locator('cx-reading-picker, .panel').locator('.note')).toHaveText('Looking for the sensors…');
    await page.keyboard.press('Escape');
    await page.getByRole('combobox', { name: 'Decimals' }).selectOption('2');
    await expect.poll(() => last(editor)).toEqual(update({ digits: 2 }));
  });
});

test.describe('how it looks', () => {
  const hex = (page: Page, caption: string) => page.getByRole('textbox', { name: `${caption}, as a hexadecimal number` });

  test('a colour is typed, taken from the design, made clearer and given back', async ({ page }) => {
    const { editor } = await open(page);
    const value = hex(page, 'Value');

    await expect(value).toHaveValue('');
    await expect(value).toHaveAttribute('placeholder', '#FFFFFFFF');
    await value.fill('ff8800');
    await value.press('Enter');
    await expect.poll(() => last(editor)).toEqual(update({ valueColor: '#FF8800' }));

    await value.fill('orange');
    await value.press('Enter');
    await expect(value).toHaveValue('#FF8800');
    expect(editor.edits).toHaveLength(1);

    await button(page, 'Choose: Value').click();

    const panel = page.getByRole('dialog', { name: 'Value' });

    await panel.getByRole('button', { name: '#D9FF8A80' }).click();
    await expect(value).toHaveValue('#D9FF8A80');
    await expect(panel.locator('.percent')).toHaveText('50 %');
    await panel.getByRole('slider', { name: 'Opacity' }).press('ArrowRight');
    await expect(value).toHaveValue('#D9FF8A8C');
    await panel.getByRole('button', { name: 'Use the default' }).click();
    await expect(panel).toHaveCount(0);
    await expect.poll(() => last(editor)).toEqual(update({ valueColor: null }));
    await expect(value).toHaveValue('');
  });

  test('Escape closes the colours and not the container', async ({ page }) => {
    await open(page);
    await page.mouse.dblclick(...(await at(page, 350, 200)));
    await button(page, 'Choose: Label').click();

    const panel = page.getByRole('dialog', { name: 'Label' });

    await expect(panel).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(panel).toHaveCount(0);
    await expect(selected(page)).toHaveText('GPU');
  });

  test('the colours of a tile are given to the others of its kind, or to none', async ({ page }) => {
    const { editor } = await open(page);

    await page.mouse.dblclick(...(await at(page, 350, 200)));
    await expect(button(page, 'Reset')).toBeDisabled();
    await hex(page, 'Value').fill('#00FF00');
    await hex(page, 'Value').press('Enter');
    await button(page, 'Copy to same kind').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'copyStyle', path: '1/0' }]);
    await tile(page, 'CPU').click();
    await expect(hex(page, 'Value')).toHaveValue('#00FF00');
    await button(page, 'Reset').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'resetColors', path: '1/1' }]);
    await expect(hex(page, 'Value')).toHaveValue('');
  });

  test('the design has one font and one opacity', async ({ page }) => {
    const { editor } = await open(page);
    const font = page.getByRole('combobox', { name: 'Font' });

    await font.fill('Consolas');
    await font.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { fontFamily: 'Consolas' } }]);

    editor.refuse = { detail: 'A design needs a font.', status: 422 };
    await font.fill('');
    await font.press('Enter');
    await expect(font).toHaveValue('Consolas');

    await page.getByRole('slider', { name: /^Opacity of the tiles/ }).press('ArrowLeft');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { tileOpacity: 0.95 } }]);
    await expect(page.getByText('Opacity of the tiles: 95 %')).toBeVisible();
  });
});

test.describe('saving', () => {
  test('nothing is saved before Save, and leaving keeps the edits', async ({ page }) => {
    const { editor } = await open(page);

    await expect(button(page, 'Save')).toBeDisabled();
    await button(page, 'Duplicate').click();
    await page.getByRole('link', { name: 'Overlays' }).click();
    await expect(page.locator('.unsaved')).toHaveText('Unsaved edits');

    await button(page, 'Edit').click();
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(4);
    await page.keyboard.press('Control+s');
    await expect(button(page, 'Save')).toBeDisabled();
    expect(editor.saves).toEqual([{ revision: 2, overwrite: false }]);

    await page.locator('cx-page-header').getByRole('button', { name: 'Close' }).click();
    await expect(page).toHaveURL(/\/overlay$/);
    await expect(page.locator('.unsaved')).toHaveCount(0);
    expect(editor.closed).toBe(1);
  });

  test('discarding asks first', async ({ page }) => {
    const { editor } = await open(page);

    await button(page, 'Duplicate').click();
    await button(page, 'Discard…').click();
    await page.getByRole('alertdialog').getByRole('button', { name: 'Cancel' }).click();
    expect(editor.closed).toBe(0);
    await button(page, 'Discard…').click();
    await page.getByRole('alertdialog').getByRole('button', { name: 'Discard' }).click();
    await expect(page).toHaveURL(/\/overlay$/);
    expect(editor.closed).toBe(1);
  });

  test('a profile changed elsewhere is only written over when somebody says so', async ({ page }) => {
    const { editor } = await open(page);

    await button(page, 'Duplicate').click();
    editor.refuse = { detail: 'My thermals was changed elsewhere meanwhile.', status: 409 };
    await button(page, 'Save').click();
    await page.getByRole('alertdialog').getByRole('button', { name: 'Save anyway' }).click();
    await expect(button(page, 'Save')).toBeDisabled();
    expect(editor.saves).toEqual([{ revision: 2, overwrite: true }]);
  });

  test('an edit on an older revision shows how the design stands now', async ({ page }) => {
    const { editor } = await open(page);

    editor.design.tiles.pop();
    editor.revision = 7;
    await button(page, 'Duplicate').click();
    await expect(page.getByRole('alert')).toContainText('another window');
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(2);
    await button(page, 'Duplicate').click();
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(3);
  });

  test('a service without an editor says so', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubOverlay(page, { profiles: ['My thermals'], noEditor: 'This build of the service has no overlay editor.' });
    await page.goto('/overlay');
    await expect(button(page, 'Edit')).toBeDisabled();
    await expect(button(page, 'Edit')).toHaveAttribute('title', 'This build of the service has no overlay editor.');
  });
});

test.describe('the layout', () => {
  for (const look of LOOKS) {
    test(`everything is in reach, ${nameOf(look)}`, async ({ page }, testInfo) => {
      await open(page, {}, stubOptionsOf(look));
      await expectNoSidewaysScroll(page);
      await expect(button(page, 'Save')).toBeInViewport();
      await expect(button(page, 'Remove')).toBeInViewport();
      await expectNoViolations(page, testInfo, `overlay-editor-${look.desktop}-${look.theme}`);

      // What opens over the page as well.
      await page.getByRole('button', { name: /^Reads:/ }).click();
      await expect(page.getByRole('listbox')).toBeInViewport();
      await expectNoViolations(page, testInfo, `overlay-editor-readings-${look.desktop}-${look.theme}`);
      await page.keyboard.press('Escape');
      await button(page, 'Choose: Value').click();
      await expect(page.getByRole('dialog', { name: 'Value' })).toBeInViewport();
      await expectNoViolations(page, testInfo, `overlay-editor-colours-${look.desktop}-${look.theme}`);
      await page.keyboard.press('Escape');

      await page.setViewportSize(NARROW);
      await expectNoSidewaysScroll(page);
      await expect(button(page, 'Save')).toBeInViewport();
      await expect(layer(page)).toBeInViewport();
    });
  }
});
