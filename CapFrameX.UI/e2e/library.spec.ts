import { Page, TestInfo, expect, test } from '@playwright/test';

import { advance, finish, importFixture, stubImport } from './import-stub';
import { stubLibrary } from './library-stub';
import { stubService } from './stub-service';

/**
 * The record library against a stubbed service of thousands of records.
 *
 * The stub of `stub-service.ts` has eight records, which is the shell's business; `library-stub.ts`
 * answers the record endpoints with as many as a test asks for.
 */

/** The size the acceptance of work package F5 names. */
const LIBRARY_SIZE = 5000;

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('record library', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test(`every one of ${LIBRARY_SIZE} records is reachable, and the list scrolls at 60 fps`, async ({ page }) => {
    // Two passes over a quarter of a million pixels at a fling's speed take about a minute.
    test.setTimeout(180_000);

    await stubService(page);
    const library = await stubLibrary(page, LIBRARY_SIZE);

    await page.goto('/analysis');

    const list = page.locator('cx-record-library [role="listbox"]');

    await expect(list.getByRole('option').first()).toBeVisible();
    await expect(page.locator('cx-record-library .count')).toHaveText(String(LIBRARY_SIZE));

    // The footer counts them too; it gives no size, which the service cannot say cheaply.
    await expect(page.locator('cx-record-library footer')).toContainText(`${LIBRARY_SIZE.toLocaleString('en-US')} captures`);

    // Only what is in view is in the page, whatever the library holds.
    const rendered = await list.getByRole('option').count();

    expect(rendered).toBeLessThan(40);

    // Scroll to the end at a steady 8,000 pixels a second - a quick fling, about 150 records a
    // second - and time every frame the page draws on the way. The list reads its pages as it goes,
    // so this measures the paging as well as the scrolling.
    const down = await scrollThrough(page, 8);

    // The last record is there, and it was reached through pages rather than one big answer.
    await expect(page.locator(`cx-record-card[data-record-id="record-${LIBRARY_SIZE}"]`)).toBeVisible();
    expect(library.listRequests.length).toBeGreaterThanOrEqual(LIBRARY_SIZE / 500);

    // Back to the top, now that everything is loaded: the list alone.
    const up = await scrollThrough(page, -8);

    for (const [name, run] of [
      ['down, reading pages', down],
      ['up, all loaded', up],
    ] as const) {
      console.log(
        `scroll ${name}: ${run.median.toFixed(1)} fps median over ${run.frames} frames ` +
          `(${(run.distance / 1000).toFixed(0)}k px in ${(run.duration / 1000).toFixed(1)} s), ` +
          `worst frame ${run.worst.toFixed(1)} ms, ${run.slow} frame(s) over 20 ms, ` +
          `${run.rendered} different first rows`,
      );
    }

    console.log(`list requests: ${library.listRequests.length}, options in the page at the start: ${rendered}`);

    // The rows moved with the scroll. At two to three records a frame the rendered rows start with
    // another record every second frame or so - the list draws ahead and only renders again once
    // that margin is used up. Without this, a list that stopped drawing would pass.
    expect(down.rendered).toBeGreaterThan(down.frames / 4);
    expect(up.rendered).toBeGreaterThan(up.frames / 4);

    expect(down.median).toBeGreaterThanOrEqual(58);
    expect(up.median).toBeGreaterThanOrEqual(58);

    // The median hides a stall: formatting every section label anew for each page cost 27 frames
    // of more than 20 ms and one of 200 while the median stayed at 59.9. A few slow frames are the
    // machine's; more are the list's.
    expect(down.slow).toBeLessThanOrEqual(5);
    expect(up.slow).toBeLessThanOrEqual(5);
  });
});

test.describe('record library: order, sections and the game filter', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('divides the list by when, by game and by day, and orders it from a menu', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 306);

    await page.goto('/analysis');

    const list = page.locator('cx-record-library');
    const sections = list.locator('.section .label');

    // Recent first: the newest capture was taken an hour ago.
    await expect(sections.first()).toHaveText(/today/i);

    // The card's second line: when, how long, and the comment where there is one.
    await expect(list.locator('cx-record-card').first()).toContainText('Run 1, preset Low');

    await list.getByRole('radio', { name: 'Game' }).click();

    await expect.poll(() => library.listRequests.at(-1)?.searchParams.get('sort')).toBe('game');
    await expect(sections.first()).toHaveText('Counter-Strike 2');

    // Under a game's label a card is titled by what the user noted, not by the game again.
    const counterStrike = library.records.filter((record) => record.gameName === 'Counter-Strike 2');

    await expect(list.locator('cx-record-card .title').first()).toHaveText(counterStrike[0].comment ?? counterStrike[0].name);

    // A game's section says how many captures it holds once the next one has begun.
    await expect(list.locator('.section').first().locator('.size')).toHaveText(String(counterStrike.length));

    await list.getByRole('radio', { name: 'Date' }).click();
    await expect.poll(() => library.listRequests.at(-1)?.searchParams.get('sort')).toBe('-created');

    // An order by frame rate has no sections, and the segmented row says so by choosing none.
    await list.getByRole('button', { name: 'Sort captures' }).click();
    await page.getByRole('menuitemradio', { name: 'Highest average' }).click();

    await expect.poll(() => library.listRequests.at(-1)?.searchParams.get('sort')).toBe('-averagefps');
    await expect(sections).toHaveCount(0);
    await expect(list.getByRole('radio', { checked: true })).toHaveCount(0);

    const fastest = Math.max(...library.records.map((record) => record.averageFps));

    await expect(list.locator('cx-record-card').first()).toContainText(String(Math.round(fastest)));
  });

  test('narrows the list to one game from the filter, and back', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 306);

    await page.goto('/analysis');

    const list = page.locator('cx-record-library');
    const doom = library.records.filter((record) => record.gameName === 'Doom: The Dark Ages').length;

    await list.getByRole('button', { name: 'Filter by game' }).click();
    await page.getByRole('menuitemradio', { name: 'Doom: The Dark Ages' }).click();

    await expect(list.locator('.count')).toHaveText(String(doom));
    await expect(list.locator('cx-record-card .title').first()).toHaveText('Doom: The Dark Ages');
    expect(library.listRequests.at(-1)?.searchParams.get('game')).toBe('Doom: The Dark Ages');

    // The filter shows itself, and takes itself away.
    await list.getByRole('button', { name: 'Show every game' }).click();
    await expect(list.locator('.count')).toHaveText('306');
  });
});

test.describe('record library: the keyboard', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('is one stop in the tab order, with a cursor the arrow keys, Home and End move and Enter opens', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 306);

    await page.goto('/analysis');

    const list = page.locator('cx-record-library [role="listbox"]');
    const search = page.locator('cx-record-library cx-search-field input');
    const newest = library.records;

    await expect(list.getByRole('option').first()).toBeVisible();

    // No card is a tab stop of its own: the list is one.
    await expect(list.locator('cx-record-card[tabindex]')).toHaveCount(0);

    // The arrow down key leads from the search field into the list, onto the open record.
    await search.focus();
    await page.keyboard.press('ArrowDown');

    await expect(list).toBeFocused();
    await expect(list).toHaveAttribute('aria-activedescendant', `cx-record-${newest[0].id}`);

    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');

    await expect(list).toHaveAttribute('aria-activedescendant', `cx-record-${newest[3].id}`);

    // The cursor is not the selection: only Enter opens.
    await expect(page.locator('cx-record-card[aria-selected="true"]')).toHaveAttribute('data-record-id', newest[0].id);
    await page.keyboard.press('Enter');
    await expect(page.locator('cx-record-card[aria-selected="true"]')).toHaveAttribute('data-record-id', newest[3].id);
    await expect(page.locator('cx-page-header h1')).toHaveText(newest[3].gameName!);

    // End reads every page and lands on the last record there is; Home goes back.
    await page.keyboard.press('End');

    const oldest = newest.at(-1)!;

    await expect(list).toHaveAttribute('aria-activedescendant', `cx-record-${oldest.id}`);
    await expect(page.locator(`cx-record-card[data-record-id="${oldest.id}"]`)).toBeInViewport();

    await page.keyboard.press('Home');
    await expect(list).toHaveAttribute('aria-activedescendant', `cx-record-${newest[0].id}`);
    await expect(page.locator(`cx-record-card[data-record-id="${newest[0].id}"]`)).toBeInViewport();

    // Page down moves by what is in view, not by one.
    await page.keyboard.press('PageDown');

    await expect
      .poll(async () => {
        const paged = await list.getAttribute('aria-activedescendant');

        return newest.findIndex((record) => `cx-record-${record.id}` === paged);
      })
      .toBeGreaterThan(5);

    // Tab leaves the list rather than walking its cards; Shift+Tab comes back to it.
    await page.keyboard.press('Tab');
    await expect(list).not.toBeFocused();
    expect(await page.evaluate(() => document.activeElement?.closest('[role="listbox"]') === null)).toBe(true);

    await page.keyboard.press('Shift+Tab');
    await expect(list).toBeFocused();
  });
});

test.describe('record library: editing and deleting', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('edits a record from its context menu, and sends only what changed', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 40);
    const target = library.records[2];

    await page.goto('/analysis');

    const card = page.locator(`cx-record-card[data-record-id="${target.id}"]`);

    await card.click({ button: 'right' });
    await page.getByRole('menuitem', { name: /Edit info/ }).click();

    const dialog = page.getByRole('dialog', { name: 'Edit info' });

    await expect(dialog).toBeVisible();
    await expect(dialog.getByLabel('Game')).toHaveValue(target.gameName!);
    await expect(dialog.getByLabel('Processor')).toHaveValue(target.processor);

    // Nothing changed, nothing to save.
    await expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled();
    await expect(dialog.locator('.note')).toHaveText('Saved in the database, with the capture.');

    await dialog.getByLabel('Comment').fill('RT Overdrive, DLSS Quality');
    await dialog.getByLabel('Graphics card').fill('RTX 5090 (undervolted)');
    await dialog.getByRole('button', { name: 'Save' }).click();

    await expect(dialog).toBeHidden();
    expect(library.edits).toEqual([
      { id: target.id, patch: { comment: 'RT Overdrive, DLSS Quality', gpu: 'RTX 5090 (undervolted)' } },
    ]);

    // The card says it at once.
    await expect(card).toContainText('RT Overdrive, DLSS Quality');
  });

  test('edits the record under the cursor with F2, and Escape leaves it as it was', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 40);

    await page.goto('/analysis');

    const list = page.locator('cx-record-library [role="listbox"]');

    await page.locator('cx-record-library cx-search-field input').focus();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('F2');

    const dialog = page.getByRole('dialog', { name: 'Edit info' });

    await expect(dialog.getByLabel('Game')).toHaveValue(library.records[1].gameName!);
    await expect(dialog.getByLabel('Game')).toBeFocused();

    await dialog.getByLabel('Game').fill('Something else');
    await page.keyboard.press('Escape');

    await expect(dialog).toBeHidden();
    expect(library.edits).toEqual([]);

    // The focus is back in the list, on the same card.
    await expect(list).toBeFocused();
    await expect(list).toHaveAttribute('aria-activedescendant', `cx-record-${library.records[1].id}`);
  });

  test('deletes the record under the cursor after asking, and opens the one that takes its place', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 40);
    const [first, second] = library.records;

    await page.goto('/analysis');

    const list = page.locator('cx-record-library [role="listbox"]');

    await expect(page.locator('cx-page-header h1')).toHaveText(first.gameName!);
    await page.locator('cx-record-library cx-search-field input').focus();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Delete');

    const question = page.getByRole('alertdialog', { name: 'Delete this capture?' });

    await expect(question).toContainText('moved to the trash');

    // Enter out of habit answers "Cancel", which has the focus.
    await page.keyboard.press('Enter');
    await expect(question).toBeHidden();
    expect(library.deleted).toEqual([]);

    await page.keyboard.press('Delete');
    await question.getByRole('button', { name: 'Delete' }).click();

    await expect(page.locator(`cx-record-card[data-record-id="${first.id}"]`)).toHaveCount(0);
    expect(library.deleted).toEqual([first.id]);
    await expect(page.locator('cx-record-library .count')).toHaveText('39');

    // The open record was deleted: the next one opens, and the cursor is on it.
    await expect(page.locator('cx-page-header h1')).toHaveText(second.gameName!);
    await expect(list).toHaveAttribute('aria-activedescendant', `cx-record-${second.id}`);
    await expect(list).toBeFocused();
  });

  test('deletes from the editor, asking over it, and says in place what the service refused', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 40);
    const target = library.records[4];

    await page.route(`**/api/records/${library.records[5].id}`, (route) =>
      route.request().method() === 'PATCH'
        ? route.fulfill({
            status: 409,
            contentType: 'application/problem+json',
            body: JSON.stringify({
              title: 'The capture behind this record could not be changed.',
              detail: 'The file is read-only.',
              status: 409,
            }),
          })
        : route.fallback(),
    );

    await page.goto('/analysis');

    // A refusal stays in the dialog, with the service's reason.
    await page.locator(`cx-record-card[data-record-id="${library.records[5].id}"]`).click({ button: 'right' });
    await page.getByRole('menuitem', { name: /Edit info/ }).click();

    const dialog = page.getByRole('dialog', { name: 'Edit info' });

    await dialog.getByLabel('Comment').fill('new');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog.getByRole('alert')).toHaveText(/could not be changed\. The file is read-only\./);
    await dialog.getByRole('button', { name: 'Cancel' }).click();

    // Delete from the editor: "No" comes back to the editor, "Delete" closes both.
    await page.locator(`cx-record-card[data-record-id="${target.id}"]`).click({ button: 'right' });
    await page.getByRole('menuitem', { name: /Edit info/ }).click();
    await dialog.getByRole('button', { name: 'Delete…' }).click();

    const question = page.getByRole('alertdialog', { name: 'Delete this capture?' });

    await question.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toBeVisible();

    await dialog.getByRole('button', { name: 'Delete…' }).click();
    await question.getByRole('button', { name: 'Delete' }).click();

    await expect(dialog).toBeHidden();
    expect(library.deleted).toEqual([target.id]);
    await expect(page.locator(`cx-record-card[data-record-id="${target.id}"]`)).toHaveCount(0);
  });
});

test.describe('record library: captures as files', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('one capture from its menu and all of them from below the list, as downloads', async ({ page }, testInfo) => {
    await stubService(page);
    const library = await stubLibrary(page, 40);
    await page.goto('/analysis');
    await page.locator(`cx-record-card[data-record-id="${library.records[2].id}"]`).click({ button: 'right' });

    const [one] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: 'Export as file…' }).click()]);
    expect(one.suggestedFilename()).toBe('CapFrameX-Game.exe-2026-12-08T161002.json');
    const footer = page.locator('cx-record-library footer');
    await expect(footer.getByRole('status')).toHaveText('Saved CapFrameX-Game.exe-2026-12-08T161002.json');
    await picture(page, testInfo, 'library-export');

    const [all] = await Promise.all([page.waitForEvent('download'), footer.getByRole('button', { name: 'Export all…' }).click()]);
    expect(all.suggestedFilename()).toBe('CapFrameX-captures-2026-12-25T160000.zip');
    expect(library.exports).toEqual([library.records[2].id, 'all']);

    // All means all: a list that shows a part of them does not offer it.
    await page.getByRole('searchbox', { name: 'Search captures' }).fill('Doom');
    await expect(footer.getByRole('button', { name: 'Export all…' })).toHaveCount(0);
  });

  test('those that are chosen, from the menu of one of them; one that is not chosen goes alone', async ({ page }) => {
    await stubService(page);
    const library = await stubLibrary(page, 40);
    const card = (index: number) => page.locator(`cx-record-card[data-record-id="${library.records[index].id}"]`);
    await page.goto('/aggregation');

    for (const index of [0, 2, 3]) {
      await card(index).click({ modifiers: ['ControlOrMeta'] });
    }

    await card(2).click({ button: 'right' });
    await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: 'Export 3 captures…' }).click()]);
    await card(1).click({ button: 'right' });
    await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: 'Export as file…' }).click()]);
    await Promise.all([page.waitForEvent('download'), page.locator('cx-record-library footer').getByRole('button', { name: 'Export 3…' }).click()]);

    const chosen = [0, 2, 3].map((index) => library.records[index].id);
    expect(library.exports).toEqual([chosen, library.records[1].id, chosen]);
  });
});

test.describe('record library: an import for who was not asked at the first start', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  /** The settings the page changes. */
  async function watchSettings(page: Page): Promise<unknown[]> {
    const seen: unknown[] = [];

    await page.route('**/api/settings', async (route) => {
      if (route.request().method() === 'PATCH') {
        seen.push(route.request().postDataJSON());
      }

      await route.fallback();
    });

    return seen;
  }

  test('offers what CapFrameX 1.x left once, imports it on request and says what it did', async ({ page }) => {
    await stubService(page);
    await stubLibrary(page, 40);
    const imports = importFixture();
    await stubImport(page, imports);

    await page.goto('/analysis');

    const offer = page.getByRole('region', { name: 'Captures from CapFrameX 1.x' });

    await expect(offer).toBeVisible();
    await expect(offer).toContainText('CapFrameX 1.x captures306');
    await expect(offer).toContainText('CapFrameX 1.x observed folder12');

    await offer.getByRole('button', { name: 'Import' }).click();

    const run = page.locator('cx-record-library').getByRole('region', { name: 'Import' });

    await expect(run.getByRole('progressbar')).toBeVisible();
    await expect(run).toContainText('0 of 318');
    expect(imports.starts).toEqual([{}]);

    finish(imports);
    await expect(run.getByRole('status')).toContainText('312 imported · 4 in the database already · 2 failed');
    await expect(run).toContainText('notes.json: The file is no capture, or it is damaged.');

    await run.getByRole('button', { name: 'Close' }).click();
    await expect(run).toBeHidden();
    await expect(offer).toBeHidden();
  });

  test('an import can be stopped from the list', async ({ page }) => {
    await stubService(page);
    await stubLibrary(page, 40);
    const imports = importFixture({ offered: true });
    advance(imports, 100);
    await stubImport(page, imports);

    await page.goto('/analysis');

    const run = page.locator('cx-record-library').getByRole('region', { name: 'Import' });

    await expect(run).toContainText('100 of 318');
    await run.getByRole('button', { name: 'Stop' }).click();
    await expect(run.getByRole('status')).toContainText('Import stopped');
    expect(imports.calls).toEqual(['cancel']);
  });

  test('"Not now" is remembered by the service, and the heading brings the offer back', async ({ page }) => {
    await stubService(page);
    await stubLibrary(page, 40);
    const imports = importFixture();
    await stubImport(page, imports);
    const settings = await watchSettings(page);

    await page.goto('/analysis');

    const offer = page.getByRole('region', { name: 'Captures from CapFrameX 1.x' });

    await offer.getByRole('button', { name: 'Not now' }).click();

    await expect(offer).toBeHidden();
    await expect.poll(() => settings).toEqual([{ import: { offered: true } }]);
    expect(imports.starts).toEqual([]);

    await page.getByRole('button', { name: 'Import captures' }).click();
    await expect(offer).toBeVisible();
  });

  test('says nothing when the user was asked before', async ({ page }) => {
    await stubService(page);
    await stubLibrary(page, 40);
    await stubImport(page, importFixture({ offered: true }));

    await page.goto('/analysis');

    await expect(page.locator('cx-record-card').first()).toBeVisible();
    await expect(page.getByRole('region', { name: 'Captures from CapFrameX 1.x' })).toHaveCount(0);

    // The button in the heading still offers it.
    await expect(page.getByRole('button', { name: 'Import captures' })).toBeVisible();
  });
});

interface ScrollRun {
  readonly median: number;
  readonly worst: number;
  readonly slow: number;
  readonly frames: number;
  readonly distance: number;
  readonly duration: number;

  /** How many different records headed the rendered rows over the frames. */
  readonly rendered: number;
}

/**
 * Scrolls the list from where it is to its far end at `pixelsPerMs`, one step per frame, and reports
 * the frames.
 *
 * Driven from inside the page so each step lands in its own frame. The step is the time since the
 * last frame times the speed, so a slow frame scrolls further rather than stretching the test. It
 * ends at the far edge once nothing more is loading.
 */
async function scrollThrough(page: Page, pixelsPerMs: number): Promise<ScrollRun> {
  return page.evaluate(
    (speed) =>
      new Promise<ScrollRun>((resolve, reject) => {
        const viewport = document.querySelector<HTMLElement>('cx-record-library cdk-virtual-scroll-viewport');

        if (!viewport) {
          reject(new Error('no list to scroll'));
          return;
        }

        const frames: number[] = [];
        const heads = new Set<string>();
        const started = performance.now();
        const from = viewport.scrollTop;
        let previous = started;

        const step = (now: number) => {
          frames.push(now - previous);

          // Which record heads what is rendered: a list that stopped drawing would keep one.
          heads.add(viewport.querySelector<HTMLElement>('cx-record-card')?.dataset['recordId'] ?? '');
          viewport.scrollTop += (now - previous) * speed;
          previous = now;

          const atEnd =
            speed > 0
              ? viewport.scrollTop + viewport.clientHeight >= viewport.scrollHeight - 1 && !viewport.querySelector('.more')
              : viewport.scrollTop <= 0;

          if (atEnd || now - started > 120_000) {
            const sorted = frames.slice(1).sort((a, b) => a - b);

            resolve({
              median: 1000 / sorted[Math.floor(sorted.length / 2)],
              worst: sorted.at(-1) ?? 0,
              slow: sorted.filter((frame) => frame > 20).length,
              frames: sorted.length,
              distance: Math.abs(viewport.scrollTop - from),
              duration: now - started,
              rendered: heads.size,
            });
          } else {
            requestAnimationFrame(step);
          }
        };

        requestAnimationFrame(step);
      }),
    pixelsPerMs,
  );
}
