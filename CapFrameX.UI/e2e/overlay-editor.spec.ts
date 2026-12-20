import { Page, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { LOOKS, NARROW, expectNoSidewaysScroll, nameOf, stubOptionsOf } from './narrow';
import { Design, IN_COLUMNS, OverlayEditorFixture, WITH_CHART, WITH_GROUP, stubEditor } from './overlay-editor-stub';
import { OverlayStubOptions, stubOverlay } from './overlay-stub';
import { stubService } from './stub-service';

/**
 * The editor of an overlay design against a stubbed service: what a pointer, a key and a field ask for, and what the
 * page makes of the answers.
 */

test.use({ viewport: { width: 1280, height: 800 } });

async function open(page: Page, options: OverlayStubOptions = {}, look = stubOptionsOf(LOOKS[0]), design?: Design) {
  await stubService(page, look);

  const overlay = await stubOverlay(page, { profiles: ['My thermals'], theme: look.theme, ...options });
  const editor = await stubEditor(page, design);

  await page.goto('/overlay/edit/profile-1');
  await expect(page.locator('cx-tile-layer')).toBeVisible();

  return { overlay, editor };
}

const layer = (page: Page) => page.locator('cx-tile-layer');
const tile = (page: Page, name: string) => page.locator('cx-tile-list .open', { hasText: name });
const selected = (page: Page) => page.locator('cx-tile-list .entry.on .name');
const place = (page: Page) => page.locator('cx-tile-inspector .place input').evaluateAll((inputs) => inputs.map((input) => (input as HTMLInputElement).value));
const inspect = (page: Page, what: 'Tile' | 'Design') => page.getByRole('radio', { name: what, exact: true }).click();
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

    await drag(page, [100, 40], [123, 273]);
    await expect(page.locator('.landing')).toBeVisible();
    await expect(page.locator('.landing .hint')).toHaveText('24, 232');
    expect(editor.edits).toEqual([]);
    expect(editor.snaps.at(-1)).toMatchObject({ path: '0', gesture: 'move', free: false, copy: false });

    await page.mouse.up();
    await expect(page.locator('.landing')).toHaveCount(0);
    expect(editor.edits).toEqual([{ revision: 1, operations: [{ op: 'placeTile', path: '0', frame: { x: 24, y: 232, width: 200, height: 80 }, copy: false }], continues: false }]);
    expect(await place(page)).toEqual(['24', '232', '200', '80']);
    await expect(page.locator('.sub')).toContainText('Edits not saved yet');

    // The picture is the edited design's.
    await expect.poll(() => overlay.previews.some((preview) => preview['editorId'] === 'e1' && preview['profileId'] === undefined)).toBe(true);
  });

  test('what is done while a moved tile is being saved is done after it, and nothing is lost', async ({ page }) => {
    const { editor } = await open(page);
    let answer = () => {};
    const held = new Promise<void>((resolve) => (answer = resolve));

    // The service takes the edit and is slow to say so.
    await page.route('**/api/overlay/editor/*/edit', async (route) => {
      await held;
      await route.fallback();
    }, { times: 1 });

    await drag(page, [100, 40], [123, 273]);
    await expect(page.locator('.landing .hint')).toHaveText('24, 232');
    await page.mouse.up();

    // A click on another tile, that one dragged on, and a key.
    await page.mouse.click(...(await at(page, 300, 40)));
    await drag(page, [300, 40], [300, 60]);
    await page.mouse.up();
    await page.keyboard.press('ArrowRight');
    expect(editor.edits).toEqual([]);
    await expect(selected(page)).toHaveText('Frame rate');

    answer();
    await expect.poll(() => editor.edits.flatMap(({ operations }) => operations.map(({ op, path, paths, x }) => [op, path ?? paths, x]))).toEqual([
      ['placeTile', '0', undefined],
      ['placeTile', '2', undefined],
      ['nudge', ['2'], 1],
    ]);
    await expect(selected(page)).toHaveText('Runs');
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
    await inspect(page, 'Design');
    await page.getByRole('switch', { name: 'Snap to tiles' }).click();
    await drag(page, [100, 40], [100, 200]);
    await expect.poll(() => editor.snaps.at(-1)?.['free']).toBe(true);
    await page.mouse.up();
  });

  test('what marks a tile lies around it, so that no text at its edge looks cut off', async ({ page }) => {
    await open(page);

    const marks = await page.locator('.selected').evaluate((selected) => {
      const tile = selected.getBoundingClientRect();
      const style = getComputedStyle(selected);
      const [width, height] = ['.handle.width', '.handle.height'].map((name) => selected.querySelector(name)!.getBoundingClientRect());

      return { border: style.borderWidth, outline: style.outlineWidth, offset: style.outlineOffset, right: width.left - tile.right, below: height.top - tile.bottom };
    });

    expect(marks).toEqual({ border: '0px', outline: '2px', offset: '0px', right: -1, below: -1 });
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

    // The same for the fields of the design, each with its own value.
    await inspect(page, 'Design');
    for (const [field, wrong, right] of [
      [page.getByRole('spinbutton', { name: 'Width', exact: true }), '100', '400'],
      [page.getByRole('spinbutton', { name: 'Cell of the grid' }), '500', '8'],
    ] as const) {
      editor.refuse = { detail: 'It is refused.', status: 422 };
      await field.fill(wrong);
      await field.press('Enter');
      await expect(page.getByRole('alert')).toHaveText('It is refused.');
      await expect(field).toHaveValue(right);
    }

    await inspect(page, 'Tile');
    const label = page.getByRole('textbox', { name: 'Label', exact: true });

    await label.fill('FPS now');
    await label.press('Enter');
    await expect(selected(page)).toHaveText('FPS now');
    await expect(page.getByRole('alert')).toHaveCount(0);

    // Ctrl+Z in a field is the field's, and nothing is taken back.
    await label.press('Control+z');
    await expect(selected(page)).toHaveText('FPS now');

    await inspect(page, 'Design');
    await page.getByRole('switch', { name: 'Show grid' }).click();
    await expect(page.locator('cx-tile-layer .grid')).toHaveCount(0);
  });

  test('what is typed stays when the answer to the last edit comes meanwhile', async ({ page }) => {
    const { editor } = await open(page);
    const fields = [
      { field: page.getByRole('spinbutton', { name: 'X of Frame rate' }), name: 'x', typed: ['16', '90'], sent: [16, 90] },
      { field: page.getByRole('textbox', { name: 'Label', exact: true }), name: 'label', typed: ['One', 'Two'], sent: ['One', 'Two'] },
      { field: page.getByRole('textbox', { name: 'Value, as a hexadecimal number' }), name: 'valueColor', typed: ['#111111', '#222222'], sent: ['#111111', '#222222'] },
    ];

    for (const { field, name, typed, sent } of fields) {
      const sentBefore = editor.edits.length;
      let answer = () => {};

      editor.answers = new Promise((done) => (answer = done));
      await field.fill(typed[0]);
      await field.press('Enter');
      await expect.poll(() => editor.edits.length).toBe(sentBefore + 1);
      await field.fill(typed[1]);

      const answered = page.waitForResponse('**/edit');

      answer();
      editor.answers = null;
      await (await answered).finished();
      await page.evaluate(() => new Promise((drawn) => requestAnimationFrame(() => requestAnimationFrame(drawn))));
      await expect(field).toHaveValue(typed[1]);
      await field.press('Enter');
      await expect.poll(() => editor.edits.slice(sentBefore).map(({ operations }) => operations[0].values)).toEqual(sent.map((value) => ({ [name]: value })));
      await expect(field).toHaveValue(typed[1]);
    }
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

    // One of them is a reading every PC has, and says that the design gets it.
    await expect(page.getByRole('group', { name: 'RTX 5080' }).getByRole('option')).toHaveText([/GPU Core\s*as GPU temperature, °C/, /GPU Core\s*Clocks MHz/]);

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

  test('a click outside closes a list the page had no time to draw yet', async ({ page }) => {
    await open(page);

    for (const opener of [reads(page), button(page, 'Choose: Value')]) {
      // Both clicks in one task, as they arrive when the page was busy.
      await opener.evaluate((field: HTMLElement) => {
        field.click();
        document.querySelector<HTMLElement>('cx-tile-inspector')!.click();
      });
      await expect(opener).toHaveAttribute('aria-expanded', 'false');
      await page.evaluate(() => new Promise((drawn) => requestAnimationFrame(() => requestAnimationFrame(drawn))));
      await expect(opener).toHaveAttribute('aria-expanded', 'false');
      await expect(page.locator('.cdk-overlay-container .panel')).toHaveCount(0);

      await opener.click();
      await expect(page.locator('.cdk-overlay-container .panel')).toHaveCount(1);
      await page.mouse.click(700, 700);
      await expect(page.locator('.cdk-overlay-container .panel')).toHaveCount(0);
    }
  });

  test('a second reading brings its unit and its fields, and goes with them', async ({ page }) => {
    const { editor } = await open(page);

    await page.getByText('Number and second reading').click();

    const second = page.getByRole('button', { name: /^Reads as well:/ });
    const separator = page.getByRole('textbox', { name: 'Between both' });

    await expect(second).toHaveText('None');
    await expect(separator).toHaveCount(0);

    // The next key is the list's, however soon it comes.
    expect(await second.evaluate((button: HTMLElement) => (button.click(), document.activeElement?.getAttribute('aria-label')))).toBe('Search: Reads as well');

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

    await expect(value).toHaveValue('#FF8800');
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
});

test.describe('charts and runs', () => {
  const line = (page: Page, number: number) => page.getByRole('group', { name: `Line ${number}` });

  test('a chart has a look, and lines that are widths of the screen unless somebody says otherwise', async ({ page }) => {
    const { editor } = await open(page, {}, undefined, WITH_CHART);

    await tile(page, 'Frame times').click();
    await page.getByRole('combobox', { name: 'Shows' }).selectOption({ label: 'Display times' });
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '3', values: { key: 'displaytimes' } }]);

    // What is so by itself is taken away and not written.
    await page.getByRole('switch', { name: 'Grid lines' }).click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '3', values: { showGridLines: true } }]);
    await page.getByRole('switch', { name: 'Outline' }).click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '3', values: { showBorder: false } }]);
    await page.getByRole('switch', { name: 'Outline' }).click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '3', values: { showBorder: null } }]);

    // A pixel in units of a design that is drawn half as large again.
    const width = page.getByRole('spinbutton', { name: 'Width of the lines' });
    await expect(width).toHaveAttribute('placeholder', '0.67 (1 px)');
    await width.fill('2');
    await width.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '3', values: { chartLineWidth: 2 } }]);
    await width.fill('');
    await width.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '3', values: { chartLineWidth: null } }]);
  });

  test('a chart gets further lines and a threshold, and loses them again', async ({ page }) => {
    const { editor } = await open(page, {}, undefined, WITH_CHART);

    await tile(page, 'Frame times').click();
    await expect(line(page, 1)).toHaveCount(0);
    await button(page, 'Add a threshold').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'addChartLine', path: '3', values: { kind: 'stutter' } }]);

    // Its series is now one of its lines.
    await expect(page.getByRole('combobox', { name: 'Shows' })).toHaveCount(0);
    await expect(line(page, 1).getByRole('combobox', { name: 'Draws' })).toHaveCount(0);

    const factor = line(page, 2).getByRole('spinbutton', { name: '× average' });
    await expect(factor).toHaveValue('2.5');
    await factor.fill('4');
    await factor.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateChartLine', path: '3', index: 1, values: { factor: 4 } }]);
    editor.refuse = { detail: 'Stutter factor must be between 1 and 10.', status: 422 };
    await factor.fill('40');
    await factor.press('Enter');
    await expect(page.getByRole('alert')).toHaveText('Stutter factor must be between 1 and 10.');
    await expect(factor).toHaveValue('4');

    const series = page.getByRole('combobox', { name: 'Series of line 1' });
    editor.refuse = { detail: 'It is refused.', status: 422 };
    await series.selectOption('displaytimes');
    await expect(page.getByRole('alert')).toHaveText('It is refused.');
    await expect(series).toHaveValue('frametimes');
    await series.selectOption('displaytimes');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateChartLine', path: '3', index: 0, values: { series: 'displaytimes' } }]);

    await line(page, 1).getByRole('textbox', { name: /^Colour/ }).fill('22cc88');
    await line(page, 1).getByRole('textbox', { name: /^Colour/ }).press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateChartLine', path: '3', index: 0, values: { color: '#22CC88' } }]);
    await line(page, 1).getByRole('textbox', { name: 'Name in the legend' }).fill('Screen');
    await line(page, 1).getByRole('textbox', { name: 'Name in the legend' }).press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateChartLine', path: '3', index: 0, values: { label: 'Screen' } }]);

    await button(page, 'Add a line').click();
    await button(page, 'Add a line').click();
    await expect(line(page, 4)).toBeVisible();
    await expect(button(page, 'Add a line')).toBeDisabled();
    await button(page, 'Remove line 2').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'removeChartLine', path: '3', index: 1 }]);
    await button(page, 'Remove line 2').click();
    await button(page, 'Remove line 2').click();
    await expect(line(page, 1)).toHaveCount(0);
    await expect(page.getByRole('combobox', { name: 'Shows' })).toBeVisible();
  });

  test('a run history has room for so many runs', async ({ page }) => {
    const { editor } = await open(page);

    await tile(page, 'Runs').click();
    const runs = page.getByRole('combobox', { name: /^Room for runs/ });
    await expect(runs).toHaveValue('3');
    await runs.selectOption('8');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '2', values: { runs: 8 } }]);
    await page.getByRole('switch', { name: 'The result below them' }).click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '2', values: { showResult: false } }]);
  });
});

test.describe('the design itself', () => {
  const number = (page: Page, name: string) => page.getByRole('spinbutton', { name, exact: true });

  async function write(page: Page, name: string, value: string) {
    await number(page, name).fill(value);
    await number(page, name).press('Enter');
  }

  test('it has a size, which its tiles can give it', async ({ page }) => {
    const { editor } = await open(page);

    await inspect(page, 'Design');
    await write(page, 'Width', '600');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { width: 600 } }]);
    await write(page, 'Height', '500');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { canvasHeight: 500 } }]);

    editor.refuse = { detail: 'The tiles reach 400 to the right. The design cannot end before them.', status: 422 };
    await write(page, 'Width', '300');
    await expect(page.getByRole('alert')).toContainText('The tiles reach 400');
    await expect(number(page, 'Width')).toHaveValue('600');

    await button(page, 'Fit to its tiles').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'fitCanvas' }]);
    await expect(number(page, 'Width')).toHaveValue('400');
    await expect(number(page, 'Height')).toHaveValue('236');
  });

  test('a slider says its number while it is dragged and sends it once', async ({ page }) => {
    const { editor } = await open(page);

    await inspect(page, 'Design');
    const scale = page.getByRole('slider', { name: /^Scale/ });
    const box = (await scale.boundingBox())!;
    await page.mouse.move(box.x + box.width / 3, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width - 2, box.y + box.height / 2, { steps: 5 });
    await expect(page.getByText('Scale: 200 %')).toBeVisible();
    expect(editor.edits).toEqual([]);
    await page.mouse.up();
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { scale: 2 } }]);
    expect(editor.edits).toHaveLength(1);

    editor.refuse = { detail: 'Tile width can only be 88 here.', status: 422 };
    const padding = page.getByRole('slider', { name: /^Padding in the tiles/ });
    await padding.press('End');
    await expect(page.getByRole('alert')).toHaveText('Tile width can only be 88 here.');
    await expect(page.getByText('Padding in the tiles: 10')).toBeVisible();
    await expect(padding).toHaveValue('10');

    await page.getByRole('slider', { name: /^Opacity of the tiles/ }).press('ArrowLeft');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { tileOpacity: 0.95 } }]);
    await expect(page.getByText('Opacity of the tiles: 95 %')).toBeVisible();

    for (const [name, field] of [
      ['Roundness of the corners', 'radius'],
      ['Space between tiles', 'gap'],
    ]) {
      await page.getByRole('slider', { name: new RegExp(`^${name}`) }).press('Home');
      await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { [field]: 0 } }]);
    }
  });

  test('its font is one the overlay draws here, or one that is typed', async ({ page }) => {
    const { editor } = await open(page);

    await inspect(page, 'Design');
    await button(page, 'Font: Segoe UI').click();
    await expect(page.getByRole('listbox', { name: 'Font' }).getByRole('group')).toHaveCount(2);
    await expect(page.getByRole('option')).toHaveText(['Consolas', 'Segoe UI', 'Arial']);
    await page.getByRole('combobox', { name: 'Search: Font' }).fill('ari');
    await page.keyboard.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { fontFamily: 'Arial' } }]);
    await expect(page.getByText('Where a PC does not have it, another font takes its place.')).toBeVisible();

    await button(page, 'Font: Arial').click();
    await page.getByRole('combobox', { name: 'Search: Font' }).fill('Comic Neue');
    await expect(page.getByRole('option')).toHaveText(['Comic Neue']);
    await page.getByRole('option').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { fontFamily: 'Comic Neue' } }]);
    await expect(page.getByText('This PC does not have it: another font takes its place.')).toBeVisible();
  });

  test('it spans the screen at an edge, and asks to be moved', async ({ page }) => {
    const { editor } = await open(page);

    await inspect(page, 'Design');
    await expect(page.getByRole('combobox', { name: 'Lies' })).toHaveCount(0);
    await page.getByRole('switch', { name: 'As wide as the screen' }).click();
    await page.getByRole('combobox', { name: 'Lies' }).selectOption({ label: 'At the bottom' });
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { edge: 'bottom' } }]);

    await expect(number(page, 'Every, seconds')).toHaveCount(0);
    await page.getByRole('switch', { name: 'Spare an OLED screen' }).click();
    await write(page, 'Every, seconds', '60');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { pixelShiftInterval: 60 } }]);
    await write(page, 'At most, pixels', '4');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { pixelShiftRadius: 4 } }]);
  });

  test('one that arranges its tiles itself has columns, until they get places', async ({ page }) => {
    const { editor } = await open(page, {}, undefined, IN_COLUMNS);

    await tile(page, 'Frame times').click();
    const span = page.getByRole('combobox', { name: 'Columns' });
    await expect(span.locator('option')).toHaveText(['1', '2']);
    await span.selectOption('1');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '1', values: { columnSpan: 1 } }]);
    await page.getByRole('region', { name: 'Room in the columns' }).getByRole('spinbutton', { name: 'Height' }).fill('120');
    await page.keyboard.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'updateTile', path: '1', values: { height: 120 } }]);

    await inspect(page, 'Design');
    await expect(number(page, 'Width')).toHaveValue('400');
    await expect(number(page, 'Height')).toHaveCount(0);
    await expect(button(page, 'Fit to its tiles')).toHaveCount(0);
    await page.getByRole('combobox', { name: 'Columns' }).selectOption('3');
    await expect.poll(() => last(editor)).toEqual([{ op: 'setDocument', values: { columns: 3 } }]);
    await button(page, 'Give the tiles places').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'enableCanvas' }]);
    await expect(number(page, 'Height')).toBeVisible();

    // Who chooses a tile wants to see its fields.
    await tile(page, 'Frame rate').click();
    await expect(page.getByRole('radio', { name: 'Tile', exact: true })).toBeChecked();
    await expect(page.getByRole('combobox', { name: 'Columns' })).toHaveCount(0);
  });
});

test.describe('adding', () => {
  const palette = (page: Page) => page.locator('cx-tile-palette');
  const item = (page: Page, name: string | RegExp) => palette(page).getByRole('button', { name, exact: typeof name === 'string' });
  const landing = (page: Page) => page.locator('cx-tile-layer .landing');
  const add = (page: Page) => page.getByRole('radio', { name: 'Add' }).click();

  /** Takes an item of the palette to a point of the design. */
  async function carry(page: Page, name: string | RegExp, x: number, y: number) {
    const from = (await item(page, name).boundingBox())!;

    await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
    await page.mouse.down();
    await page.mouse.move(...(await at(page, x, y)), { steps: 6 });
  }

  test('a click puts a tile to the level being edited, by the mouse and by the keyboard', async ({ page }) => {
    const { editor } = await open(page);

    await add(page);
    await item(page, 'Text').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'addTile', path: '', tile: { kind: 'text' } }]);
    await expect(page.getByRole('combobox', { name: 'Shown as' })).toHaveValue('text');

    await page.getByRole('radio', { name: 'Tiles' }).click();
    await expect(selected(page)).toHaveText('Text');
    await button(page, 'Edit the tiles in Hardware').click();
    await add(page);
    await palette(page).getByRole('searchbox').fill('gpu temp');

    // By its meaning, and the sensor behind it.
    await expect(palette(page).locator('.item')).toHaveCount(2);
    await item(page, /^GPU temperature/).press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ op: 'addTile', path: '1', tile: { kind: 'metric', key: 'gpuTemp' } }]);

    // What this PC does not have is there, and nothing happens.
    await palette(page).getByRole('searchbox').fill('display time');
    await expect(item(page, /^Display time/)).toHaveAttribute('aria-disabled', 'true');
    await item(page, /^Display time/).click({ force: true });
    expect(editor.edits).toHaveLength(2);

    await palette(page).getByRole('searchbox').fill('threads');
    await item(page, /^Core \/ threads/).click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'addTile', path: '1', tile: { kind: 'group', key: 'role:cpu-loads' } }]);
  });

  test('a tile that is dragged lands where its outline is, and only once', async ({ page }) => {
    const { editor } = await open(page);

    await add(page);
    await carry(page, 'Text', 101, 250);
    await expect(landing(page).locator('.hint')).toHaveText('104, 248');
    expect(editor.snaps.at(-1)).toMatchObject({ path: '', gesture: 'add', tile: { kind: 'text' }, free: false });
    await page.mouse.up();
    await expect.poll(() => editor.edits.map((edit) => edit.operations)).toEqual([[{ op: 'addTile', path: '', tile: { kind: 'text' }, frame: { x: 104, y: 248, width: 96, height: 64 } }]]);
    await expect(landing(page)).toHaveCount(0);

    // Into the container below the pointer, whose inner edge is 10 further in. The editor goes there with it.
    await carry(page, 'Icon', 300, 170);
    await expect(landing(page).locator('.hint')).toHaveText('288, 64');
    await page.mouse.up();
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'addTile', path: '1', frame: { x: 288, y: 64 } }]);
    await page.getByRole('radio', { name: 'Tiles' }).click();
    await expect(page.locator('cx-tile-list .name')).toHaveText(['GPU', 'CPU', 'Icon']);
  });

  test('Escape and a drop beside the picture bring nothing', async ({ page }) => {
    const { editor } = await open(page);

    await page.mouse.dblclick(...(await at(page, 350, 200)));
    await add(page);
    await carry(page, 'Text', 100, 60);
    await expect(landing(page)).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(landing(page)).toHaveCount(0);
    await page.mouse.move(...(await at(page, 120, 80)));
    await expect(landing(page)).toHaveCount(0);
    await page.mouse.up();

    await carry(page, 'Text', 100, 60);
    await expect(landing(page)).toBeVisible();
    await page.mouse.move(1200, 60);
    await expect(landing(page)).toHaveCount(0);
    await page.mouse.up();

    // Still in the container: Escape was the drag's.
    await page.getByRole('radio', { name: 'Tiles' }).click();
    await expect(page.locator('cx-tile-list .name')).toHaveText(['GPU', 'CPU']);
    expect(editor.edits).toEqual([]);
  });

  test('a reading dropped on a tile takes the place of what it read', async ({ page }) => {
    const { editor } = await open(page);

    await add(page);
    await palette(page).getByRole('searchbox').fill('gpu');
    await carry(page, /^GPU hot spot/, 60, 40);
    await expect(landing(page).locator('.hint')).toHaveText('Frame rate reads it');
    await page.mouse.up();
    await expect.poll(() => last(editor)).toEqual([{ op: 'bindTile', path: '0', tile: { kind: 'metric', key: 'gpuHotSpot' } }]);

    // A tile that reads nothing has no use for it: there it becomes a tile of its own.
    await carry(page, /^GPU hot spot/, 300, 40);
    await expect(landing(page).locator('.hint')).toHaveText('304, 40');
    await page.mouse.up();
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'addTile', path: '' }]);
  });

  test('a new container is empty, and can be entered and filled', async ({ page }) => {
    const { editor } = await open(page);

    await add(page);
    await item(page, 'Container').click();
    await page.getByRole('radio', { name: 'Tiles' }).click();
    await button(page, 'Edit the tiles in Container').click();
    await expect(page.locator('cx-tile-list .nothing')).toContainText('Nothing is in it yet.');
    await button(page, 'Add tiles').click();
    await item(page, 'Gauge').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'addTile', path: '3', tile: { kind: 'gauge' } }]);
    await page.keyboard.press('Control+z');
    await page.getByRole('radio', { name: 'Tiles' }).click();
    await expect(page.locator('cx-tile-list .nothing')).toBeVisible();
    await page.keyboard.press('Control+z');
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(3);
  });
});

test.describe('pictures', () => {
  const uri = (editor: OverlayEditorFixture) => {
    const operation = last(editor)?.[0] as { tile?: { dataUri: string }; values?: { dataUri: string } } | undefined;

    return operation?.tile?.dataUri ?? operation?.values?.dataUri ?? '';
  };

  /** A picture nobody can make small: every pixel is another colour. */
  const noise = (page: Page, width: number, height: number, type: string) =>
    page.evaluate(
      ([w, h, mime]) => {
        const canvas = document.createElement('canvas');
        const context = canvas.getContext('2d')!;

        canvas.width = Number(w);
        canvas.height = Number(h);

        const image = context.createImageData(canvas.width, canvas.height);

        for (let at = 0; at < image.data.length; at++) {
          image.data[at] = at % 4 === 3 ? 255 : Math.random() * 256;
        }

        context.putImageData(image, 0, 0);

        return canvas.toDataURL(String(mime), 1).split(',')[1];
      },
      [width, height, type],
    );

  const sizeOf = (page: Page, dataUri: string) =>
    page.evaluate(async (source) => {
      const image = new Image();

      image.src = source;
      await image.decode();

      return [image.naturalWidth, image.naturalHeight];
    }, dataUri);

  const choose = (page: Page, name: string, mimeType: string, buffer: Buffer) => page.locator('cx-tile-palette input[type=file]').setInputFiles({ name, mimeType, buffer });

  test('a small one is taken as it is, a large one made smaller, and a drawing becomes a picture', async ({ page }) => {
    const { editor } = await open(page);

    await page.getByRole('radio', { name: 'Add' }).click();

    const small = await noise(page, 40, 20, 'image/png');

    await choose(page, 'small.png', 'image/png', Buffer.from(small, 'base64'));
    await expect.poll(() => uri(editor)).toBe(`data:image/png;base64,${small}`);

    for (const [name, type] of [
      ['photo.jpg', 'image/jpeg'],
      ['shot.png', 'image/png'],
    ]) {
      const before = editor.edits.length;

      await choose(page, name, type, Buffer.from(await noise(page, 1600, 800, type), 'base64'));
      await expect.poll(() => editor.edits.length).toBe(before + 1);
      expect(uri(editor).startsWith(`data:${type};base64,`)).toBe(true);
      expect(Buffer.from(uri(editor).split(',')[1], 'base64').length).toBeLessThanOrEqual(128 * 1024);

      const [width, height] = await sizeOf(page, uri(editor));

      expect(width).toBeLessThanOrEqual(1024);
      expect(Math.abs(width / height - 2)).toBeLessThan(0.03);
    }

    // However it says its size: drawn as large as a design takes it.
    for (const size of ['width="30" height="10"', 'viewBox="5 5 60 20"', 'width="100%" viewBox="0 0 6 2"']) {
      const before = editor.edits.length;

      await choose(page, 'mark.svg', 'image/svg+xml', Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" ${size}><rect x="1" y="1" width="20" height="8" fill="#8ee53f"/></svg>`));
      await expect.poll(() => editor.edits.length).toBe(before + 1);
      expect(uri(editor).startsWith('data:image/png;base64,')).toBe(true);
      expect(await sizeOf(page, uri(editor))).toEqual([1024, 341]);
    }
  });

  test('a file that is no picture says so', async ({ page }) => {
    const { editor } = await open(page);

    await page.getByRole('radio', { name: 'Add' }).click();

    for (const [name, content, reason] of [
      ['notes.txt', 'Hello', 'notes.txt is no PNG, JPEG or SVG file.'],
      ['broken.png', 'Hello', 'broken.png cannot be read as a picture.'],
      ['empty.svg', '<svg xmlns="http://www.w3.org/2000/svg"/>', 'empty.svg is no drawing with a size.'],
    ]) {
      await choose(page, name, 'application/octet-stream', Buffer.from(content));
      await expect(page.getByRole('alert')).toHaveText(reason);
    }

    expect(editor.edits).toEqual([]);
  });

  /** A file of another window over a point of the page. */
  async function bring(page: Page, type: 'dragover' | 'drop', point: [number, number], names: string[]) {
    const picture = await noise(page, 8, 8, 'image/png');
    const transfer = await page.evaluateHandle(
      ([content, ...files]) => {
        const data = new DataTransfer();
        const bytes = Uint8Array.from(atob(content), (char) => char.charCodeAt(0));

        files.forEach((name) => data.items.add(new File([bytes], name, { type: 'image/png' })));

        return data;
      },
      [picture, ...names],
    );

    await page.locator('cx-overlay-stage .box').dispatchEvent(type, { dataTransfer: transfer, clientX: point[0], clientY: point[1], bubbles: true, cancelable: true });
  }

  test('a file is dropped into the design, or on a picture in its place', async ({ page }) => {
    const { editor } = await open(page);
    const free = await at(page, 101, 250);

    await bring(page, 'dragover', free, ['mark.png']);
    await expect(page.locator('cx-tile-layer .landing .hint')).toHaveText('104, 248');
    await bring(page, 'drop', free, ['mark.png']);
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'addTile', path: '', frame: { x: 104, y: 248 }, tile: { kind: 'image' } }]);
    expect(uri(editor)).toContain('data:image/png;base64,');

    await bring(page, 'dragover', [free[0] + 10, free[1] + 10], ['other.png']);
    await expect(page.locator('cx-tile-layer .landing .hint')).toHaveText('In place of this picture');
    await bring(page, 'drop', [free[0] + 10, free[1] + 10], ['other.png']);
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'updateTile', path: '3' }]);
    await expect(page.locator('cx-tile-layer .landing')).toHaveCount(0);

    await bring(page, 'dragover', free, ['one.png', 'two.png']);
    await bring(page, 'drop', free, ['one.png', 'two.png']);
    await expect(page.getByRole('alert')).toHaveText('One picture at a time.');
    expect(editor.edits).toHaveLength(2);

    // The fields have the picture's size, and another way to exchange it.
    await expect(page.locator('cx-tile-inspector .picture')).toContainText('64 × 32, 2 KB');
    await page.locator('cx-tile-inspector input[type=file]').setInputFiles({ name: 'third.png', mimeType: 'image/png', buffer: Buffer.from(await noise(page, 9, 9, 'image/png'), 'base64') });
    await expect.poll(() => editor.edits.length).toBe(3);
    expect(last(editor)).toMatchObject([{ op: 'updateTile', path: '3' }]);
  });
});

test.describe('several tiles', () => {
  const chosen = (page: Page) => page.locator('cx-tile-list .entry.too .name, cx-tile-list .entry.on .name');

  test('Ctrl and a click select one more or one less, and what is done is done to all', async ({ page }) => {
    const { editor } = await open(page);

    await page.mouse.click(...(await at(page, 300, 40)));
    await page.keyboard.down('Control');
    await page.mouse.click(...(await at(page, 100, 40)));
    await page.keyboard.up('Control');
    await expect(page.getByRole('heading', { name: '2 tiles selected' })).toBeVisible();
    await expect(chosen(page)).toHaveText(['Frame rate', 'Runs']);

    // The fields are those of the one that came last, and nobody resizes two.
    await expect(selected(page)).toHaveText('Frame rate');
    await expect(page.locator('.selected.too')).toHaveCount(1);
    await expect(page.locator('.handle')).toHaveCount(0);

    await page.keyboard.press('ArrowDown');
    await expect.poll(() => last(editor)).toEqual([{ op: 'nudge', paths: ['2', '0'], x: 0, y: 1 }]);
    await expect(chosen(page)).toHaveText(['Frame rate', 'Runs']);

    // In the list, also with the keyboard alone; one stays selected.
    await tile(page, 'Runs').click({ modifiers: ['Control'] });
    await expect(chosen(page)).toHaveText(['Frame rate']);
    await tile(page, 'Frame rate').press('Control+Enter');
    await expect(chosen(page)).toHaveText(['Frame rate']);
    await tile(page, 'Runs').press('Control+Space');
    await expect(chosen(page)).toHaveText(['Frame rate', 'Runs']);
    await expect(tile(page, 'Runs')).toHaveAttribute('aria-pressed', 'true');

    await button(page, 'Remove').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'removeTile', paths: ['0', '2'] }]);
    await expect(page.locator('cx-tile-list .entry')).toHaveText([/Hardware/]);
  });

  test('the pointer moves all of them, and a click on one leaves that one selected', async ({ page }) => {
    const { editor } = await open(page);

    await tile(page, 'Frame rate').click();
    await tile(page, 'Runs').click({ modifiers: ['Control'] });
    await drag(page, [100, 40], [107, 57]);
    await expect(page.locator('.landing .hint')).toHaveText('8, 16');

    // The box around both, and neither of them catches it.
    expect(editor.snaps.at(-1)).toMatchObject({ path: '0', paths: ['0', '2'], gesture: 'move', frame: { width: 400, height: 80 } });
    await page.mouse.up();
    await expect.poll(() => last(editor)).toEqual([{ op: 'placeTile', paths: ['0', '2'], frame: { x: 8, y: 16, width: 400, height: 80 }, copy: false }]);
    await expect(chosen(page)).toHaveText(['Frame rate', 'Runs']);

    await page.mouse.click(...(await at(page, 100, 50)));
    await expect(chosen(page)).toHaveText(['Frame rate']);
    expect(editor.edits).toHaveLength(1);

    // One that is not selected goes alone, with Ctrl as a copy.
    await page.keyboard.down('Control');
    await drag(page, [300, 50], [300, 270]);
    await page.mouse.up();
    await page.keyboard.up('Control');
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'placeTile', path: '2', copy: true }]);
  });
});

test.describe('containers', () => {
  test('tiles go into one of their own, into one they are dragged on, and out again', async ({ page }) => {
    const { editor } = await open(page);

    await drag(page, [50, 40], [150, 160]);
    await expect(page.locator('.landing .hint')).toHaveText('Into "Hardware"');
    expect(editor.snaps.at(-1)).toMatchObject({ path: '0', parent: '1', frame: { x: expect.closeTo(90, 0), y: expect.closeTo(10, 0) } });
    await page.mouse.up();
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'moveTile', paths: ['0'], parent: '1', copy: false }]);

    // The container it went into is the level now.
    await expect(page.locator('.way')).toHaveText(/Design.*Hardware/);
    await expect(selected(page)).toHaveText('Frame rate');

    // On the way back above the list it leaves it.
    const back = (await button(page, 'Design').boundingBox())!;
    const from = (await page.locator('.selected').boundingBox())!;

    await page.mouse.move(from.x + 20, from.y + from.height - 10);
    await page.mouse.down();
    await page.mouse.move(back.x + 10, back.y + 8, { steps: 6 });
    await expect(page.locator('.step.below')).toHaveText('Design');
    await expect(page.locator('.landing')).toHaveCount(0);
    await page.mouse.up();
    await expect.poll(() => last(editor)).toEqual([{ op: 'moveTile', paths: ['0/2'], parent: '', copy: false }]);
    await expect(page.locator('.step.below')).toHaveCount(0);

    await button(page, 'Put into a container').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'placeIntoContainer', paths: ['2'] }]);
    await expect(selected(page)).toHaveText('Container');

    // The same without a pointer.
    await page.getByRole('combobox', { name: 'Lies in' }).selectOption({ label: '\u00a0\u00a0Hardware' });
    await expect.poll(() => last(editor)).toEqual([{ op: 'moveTile', paths: ['2'], parent: '0' }]);
    await button(page, 'Take out of the container').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'moveTile', paths: ['0/2'], parent: '' }]);
  });

  test('one is resized with or without what it holds, and trimmed to it', async ({ page }) => {
    const { editor } = await open(page);

    await tile(page, 'Hardware').click();

    // By its name: until the page is drawn again the field is the one of the tile before.
    const width = page.getByRole('spinbutton', { name: 'Width of Hardware' });

    await width.fill('320');
    await width.press('Enter');
    await expect.poll(() => last(editor)).toEqual(update({ frameWidth: 320 }, '1'));

    await page.getByRole('switch', { name: 'Scale with the container' }).click();
    await width.fill('300');
    await width.press('Enter');
    await expect.poll(() => last(editor)).toEqual([{ ...update({ frameWidth: 300 }, '1')[0], keepContents: true }]);

    const handle = (await page.locator('.handle.height').boundingBox())!;

    await page.mouse.move(handle.x + 8, handle.y + 5);
    await page.mouse.down();
    await page.mouse.move(handle.x + 8, handle.y + 45, { steps: 4 });
    await expect(page.locator('.landing')).toBeVisible();
    expect(editor.snaps.at(-1)).toMatchObject({ gesture: 'height', keepContents: true });
    await page.mouse.up();
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'placeTile', path: '1', keepContents: true }]);

    await button(page, 'Trim to its tiles').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'trimContainer', path: '1' }]);
  });
});

test.describe('groups', () => {
  test('a group has its arrangement, its readings and their labels', async ({ page }) => {
    const { editor } = await open(page, {}, undefined, WITH_GROUP);

    await tile(page, 'Cores').click();
    await expect(page.getByRole('combobox', { name: 'Shown as' })).toHaveValue('bar');
    await expect(page.getByRole('spinbutton', { name: 'Width of a bar' })).toHaveValue('40');
    await page.getByRole('combobox', { name: 'Rows' }).selectOption('2');
    await expect.poll(() => last(editor)).toEqual(update({ groupRows: 2 }, '3'));
    await page.getByRole('switch', { name: 'A row for each sort of core' }).click();
    await expect.poll(() => last(editor)).toEqual(update({ groupByCoreType: true }, '3'));
    await page.getByRole('switch', { name: 'Show the labels' }).click();
    await expect.poll(() => last(editor)).toEqual(update({ groupShowLabels: false }, '3'));
    await button(page, 'Fit the height to its readings').click();
    await expect.poll(() => last(editor)).toEqual([{ op: 'fitGroupToContent', path: '3' }]);

    const rows = page.getByRole('list', { name: 'Readings of the tile' }).getByRole('listitem');
    const members = (members: unknown[]) => [{ op: 'updateGroupMembers', path: '3', members }];

    // The name is the one of this PC; what it does not have is greyed.
    await expect(rows).toHaveCount(3);
    await expect(rows.nth(2)).toHaveClass(/missing/);
    await page.getByRole('checkbox', { name: 'Show Core #2' }).check();
    await expect.poll(() => last(editor)).toEqual(members([{ index: 1, shown: true }]));
    await page.getByRole('textbox', { name: 'Label of Core #1' }).fill('first');
    await page.getByRole('textbox', { name: 'Label of Core #1' }).press('Enter');
    await expect.poll(() => last(editor)).toEqual(members([{ index: 0, label: 'first' }]));
    await expect(button(page, 'Show all')).toBeDisabled();

    editor.refuse = { detail: 'Keep at least one reading selected in this group.', status: 422 };
    await page.getByRole('checkbox', { name: 'Show Core #2' }).click();
    await expect(page.getByRole('alert')).toContainText('Keep at least one');
    await expect(page.getByRole('checkbox', { name: 'Show Core #2' })).toBeChecked();

    await button(page, 'Add missing ones').click();
    await expect(page.getByRole('status')).toHaveText('One reading was added.');
    await expect(rows).toHaveCount(4);
    await button(page, 'Add missing ones').click();
    await expect(page.getByRole('status')).toHaveText('It has all that this PC has of them.');
    await button(page, 'Number them').click();
    await expect(page.getByRole('textbox', { name: 'Label of Core #1' })).toHaveValue('1');
    await expect(page.getByRole('status')).toHaveCount(0);

    await page.getByRole('combobox', { name: 'Reads', exact: true }).selectOption({ label: 'CPU core clocks (2 × MHz)' });
    await expect.poll(() => last(editor)).toEqual(update({ groupKey: 'role:cpu-clocks' }, '3'));
  });

  test('one that 1.x bound to the sensors of a PC says so, and can be given those of this one', async ({ page }) => {
    const design = structuredClone(WITH_GROUP);
    const group = design.tiles[3].group!;

    design.tiles[3].group = { ...group, readings: { key: 'device:Cpu%2FRyzen/cpu-loads|%|P', name: 'CPU core / thread loads, P-cores' } };
    await open(page, {}, undefined, design);
    await tile(page, 'Cores').click();

    const readings = page.getByRole('combobox', { name: 'Reads', exact: true });

    await expect(readings.locator('option:checked')).toHaveText('CPU core / thread loads, P-cores, of one PC');
    await readings.selectOption('role:cpu-loads');
    await expect(readings.locator('option:checked')).toHaveText('CPU core / threads (3 × %)');
  });
});

test.describe('another overlay', () => {
  const dialog = (page: Page) => page.getByRole('dialog', { name: 'Tiles of another overlay' });

  test('gives some of its tiles, or all', async ({ page }) => {
    const { editor } = await open(page, { profiles: ['My thermals', 'Second'] });

    await page.getByRole('radio', { name: 'Add' }).click();
    await button(page, 'From another overlay…').click();

    // Not from itself: the first one is the user's other overlay.
    await expect(dialog(page).getByRole('radio', { checked: true })).toContainText('Second');
    await expect(dialog(page).getByRole('radio', { name: /My thermals/ })).toHaveCount(0);
    await expect(button(page, 'Add 2 tiles')).toBeEnabled();
    expect(editor.looked).toEqual(['profile-2']);

    await dialog(page).getByRole('checkbox', { name: 'Theirs' }).uncheck();
    await expect(dialog(page).getByRole('checkbox', { name: 'Everything' })).toHaveJSProperty('indeterminate', true);

    editor.refuse = { detail: 'A design supports at most 64 tiles.', status: 422 };
    await button(page, 'Add one tile').click();
    await expect(dialog(page).getByRole('alert')).toHaveText('A design supports at most 64 tiles.');
    await button(page, 'Add one tile').click();
    await expect(dialog(page)).toHaveCount(0);
    expect(last(editor)).toEqual([{ op: 'mergeProfile', profile: 'profile-2', parts: [1] }]);
    await expect(page.getByRole('alert')).toHaveCount(0);

    // A shipped one, found by its name, as a whole.
    await button(page, 'From another overlay…').click();
    await dialog(page).getByRole('radio', { checked: true }).press('ArrowDown');
    await expect(dialog(page).getByRole('radio', { checked: true })).toContainText('Comes with CapFrameX');
    await button(page, 'Add 2 tiles').click();
    await expect.poll(() => last(editor)).toMatchObject([{ op: 'mergeProfile' }]);
    expect(last(editor)![0]).not.toHaveProperty('parts');
    await page.getByRole('radio', { name: 'Tiles' }).click();
    await expect(page.locator('cx-tile-list .entry')).toHaveCount(6);
    await expect(page.getByRole('heading', { name: '2 tiles selected' })).toBeVisible();
  });

  for (const look of LOOKS) {
    test(`can be read and reached, ${nameOf(look)}`, async ({ page }, testInfo) => {
      await open(page, {}, stubOptionsOf(look));
      await page.getByRole('radio', { name: 'Add' }).click();
      await button(page, 'From another overlay…').click();
      await expect(dialog(page).getByRole('checkbox', { name: 'Theirs' })).toBeVisible();
      await expectNoViolations(page, testInfo, `overlay-editor-other-${look.desktop}-${look.theme}`);
    });
  }
});

test.describe('a new overlay', () => {
  const begin = async (page: Page, look = stubOptionsOf(LOOKS[0])) => {
    await stubService(page, look);

    const overlay = await stubOverlay(page, { profiles: ['My thermals'], theme: look.theme });

    await stubEditor(page);
    await page.goto('/overlay');
    await button(page, 'New overlay').click();
    await expect(page.getByRole('dialog', { name: 'New overlay' })).toBeVisible();

    return overlay;
  };
  const name = (page: Page) => page.getByRole('textbox', { name: 'Name of the overlay' });

  test('begins with a template, under its name or another one', async ({ page }) => {
    const overlay = await begin(page);
    const cards = page.getByRole('radiogroup', { name: 'Template' }).getByRole('radio');

    await expect(cards).toHaveCount(4);
    await expect(page.getByRole('radio', { name: 'Empty' })).toBeChecked();
    await expect(name(page)).toHaveValue('New overlay');
    await expect.poll(() => new Set(overlay.previews.map((preview) => preview['templateId']))).toContain('compact');

    // The arrow keys choose, and the name follows until somebody writes one.
    await page.getByRole('radio', { name: 'Empty' }).press('ArrowRight');
    await expect(page.getByRole('radio', { name: 'Benchmark' })).toBeFocused();
    await expect(name(page)).toHaveValue('Benchmark');

    await page.getByRole('combobox', { name: 'Sort of templates' }).selectOption('Hardware');
    await expect(cards).toHaveText(['Thermals']);
    await expect(button(page, 'Create and edit')).toBeDisabled();
    await page.getByRole('combobox', { name: 'Sort of templates' }).selectOption('All');
    await page.getByRole('searchbox', { name: 'Search templates' }).fill('four tiles');
    await expect(cards).toHaveText(['Compact']);
    await cards.first().click();

    // A name that is taken keeps the dialog.
    await name(page).fill('My thermals');
    await button(page, 'Create and edit').click();
    await expect(page.getByRole('alert')).toContainText('There is already a profile');
    await name(page).fill('My own');
    await name(page).press('Enter');
    await expect(page).toHaveURL(/\/overlay\/edit\/profile-2$/);
    await expect(page.locator('cx-page-header')).toContainText('My own');
    expect(overlay.created).toEqual([
      { template: 'compact', name: 'My thermals' },
      { template: 'compact', name: 'My own' },
    ]);
  });

  test('is not made when the dialog is left', async ({ page }) => {
    const overlay = await begin(page);

    await page.keyboard.press('Escape');
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(button(page, 'New overlay')).toBeFocused();
    expect(overlay.created).toEqual([]);
  });

  for (const look of LOOKS) {
    test(`can be read and reached, ${nameOf(look)}`, async ({ page }, testInfo) => {
      await begin(page, stubOptionsOf(look));
      await expect(page.locator('cx-new-overlay-dialog img').first()).toBeVisible();
      await expectNoViolations(page, testInfo, `new-overlay-${look.desktop}-${look.theme}`);
      await page.setViewportSize({ width: 1000, height: 600 });
      await expect(button(page, 'Create and edit')).toBeInViewport();
    });
  }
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
      await open(page, {}, stubOptionsOf(look), WITH_GROUP);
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
      await page.getByRole('radio', { name: 'Add' }).click();
      await expectNoViolations(page, testInfo, `overlay-editor-add-${look.desktop}-${look.theme}`);
      await page.getByRole('radio', { name: 'Tiles' }).click();
      await inspect(page, 'Design');
      await page.getByRole('switch', { name: 'As wide as the screen' }).click();
      await page.getByRole('switch', { name: 'Spare an OLED screen' }).click();
      await expect(page.getByRole('spinbutton', { name: 'At most, pixels' })).toBeVisible();
      await expectNoViolations(page, testInfo, `overlay-editor-design-${look.desktop}-${look.theme}`);

      await tile(page, 'Cores').click();
      await tile(page, 'Runs').click({ modifiers: ['Control'] });
      await tile(page, 'Cores').click({ modifiers: ['Control'] });
      await tile(page, 'Cores').click({ modifiers: ['Control'] });
      await expect(page.getByRole('heading', { name: '2 tiles selected' })).toBeInViewport();
      await expect(page.getByRole('heading', { name: 'Its readings' })).toBeVisible();
      await expectNoViolations(page, testInfo, `overlay-editor-group-${look.desktop}-${look.theme}`);

      await page.setViewportSize(NARROW);
      await expectNoSidewaysScroll(page);
      await expect(button(page, 'Save')).toBeInViewport();
      await expect(layer(page)).toBeInViewport();
    });
  }
});
