import { Page, expect, test } from '@playwright/test';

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
    const paged = await list.getAttribute('aria-activedescendant');

    expect(newest.findIndex((record) => `cx-record-${record.id}` === paged)).toBeGreaterThan(5);

    // Tab leaves the list rather than walking its cards; Shift+Tab comes back to it.
    await page.keyboard.press('Tab');
    await expect(list).not.toBeFocused();
    expect(await page.evaluate(() => document.activeElement?.closest('[role="listbox"]') === null)).toBe(true);

    await page.keyboard.press('Shift+Tab');
    await expect(list).toBeFocused();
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
