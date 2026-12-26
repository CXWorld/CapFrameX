import { readFileSync } from 'node:fs';

import { Locator, Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { stubLibrary } from './library-stub';
import { COLUMNS, DEFAULT_COLUMNS, ReportSection, rowValues, stubReport } from './report-stub';
import { DesktopReport, stubService } from './stub-service';

/**
 * The report view against a stubbed service: the record library as its list, `POST /api/report`
 * and the settings' report section answered by `report-stub.ts`.
 */

interface OpenOptions {
  size?: number;
  desktop?: DesktopReport;
  theme?: 'light' | 'dark';
  section?: Partial<ReportSection>;
}

async function open(page: Page, options: OpenOptions = {}) {
  await stubService(page, { desktop: options.desktop, theme: options.theme });
  const library = await stubLibrary(page, options.size ?? 40);
  const report = await stubReport(page, library, { theme: options.theme, section: options.section });

  await page.goto('/report');
  await expect(card(page, 'record-1')).toBeVisible();

  return { library, report };
}

function card(page: Page, id: string): Locator {
  return page.locator(`cx-record-card[data-record-id="${id}"]`);
}

/** Chooses the records in this order: a click for the first, Ctrl+click for the others. */
async function choose(page: Page, ids: readonly string[]): Promise<void> {
  for (const [index, id] of ids.entries()) {
    await card(page, id).click({ modifiers: index === 0 ? [] : ['Control'] });
  }
}

/** A heading's button, by its whole name: the column's name and its unit. */
function sortButton(page: Page, name: string): Locator {
  return table(page).getByRole('button', { name, exact: true });
}

function table(page: Page): Locator {
  return page.locator('cx-report-table table');
}

/** The game cell of every body row, top to bottom. */
async function games(page: Page): Promise<string[]> {
  return (await table(page).locator('tbody th').allTextContents()).map((text) => text.trim());
}

async function headings(page: Page): Promise<string[]> {
  return (await table(page).locator('thead th .name').allTextContents()).map((text) => text.trim());
}

/** The cells of one column, top to bottom, by its heading's name. */
async function columnCells(page: Page, name: string): Promise<string[]> {
  const index = (await headings(page)).indexOf(name);

  expect(index, `no column ${name}`).toBeGreaterThan(0);

  return (await table(page).locator(`tbody tr > :nth-child(${index + 1})`).allTextContents()).map((text) => text.trim());
}

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

const DEFAULT_NAMES = ['Game', ...DEFAULT_COLUMNS.map((key) => COLUMNS.find((column) => column.key === key)!.name)];

test.describe('report', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('with nothing chosen it says how to choose, and asks the service for nothing', async ({ page }, testInfo) => {
    const { report } = await open(page);

    await expect(page.getByText('Choose the captures to report')).toBeVisible();
    await expect(page.locator('cx-report-table')).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Save CSV' })).toBeDisabled();
    expect(report.requests).toEqual([]);

    await expectNoViolations(page, testInfo, 'report-empty');
  });

  test('a row per chosen capture, in the order chosen, from one request', async ({ page }) => {
    const { library, report } = await open(page);

    await choose(page, ['record-3', 'record-1', 'record-5']);

    await expect(table(page).locator('tbody tr')).toHaveCount(3);
    expect(await games(page)).toEqual(['record-3', 'record-1', 'record-5'].map((id) => library.records.find((record) => record.id === id)!.gameName));
    expect(report.requests.at(-1)).toEqual({ ids: ['record-3', 'record-1', 'record-5'], usePmdValues: false });
    expect(await headings(page)).toEqual(DEFAULT_NAMES);
    await expect(page.locator('cx-page-header p')).toHaveText('3 captures · 3 games · 21 of 39 columns');

    // A number in tabular figures, to the column's places; a value the capture cannot give is empty.
    const average = await columnCells(page, 'Average');
    expect(average).toEqual(['record-3', 'record-1', 'record-5'].map((id) => library.records.find((record) => record.id === id)!.averageFps.toFixed(1)));
    await expect(table(page).locator('td.num').first()).toHaveCSS('font-variant-numeric', 'tabular-nums');

    // Taking one out of the choice takes its row away.
    await card(page, 'record-1').click({ modifiers: ['Control'] });
    await expect(table(page).locator('tbody tr')).toHaveCount(2);
  });

  test('the column picker shows and hides columns, keeps its menu open, and the settings keep the choice', async ({ page }) => {
    const { report } = await open(page);

    await choose(page, ['record-1', 'record-2']);
    await expect(table(page).locator('tbody tr')).toHaveCount(2);

    await page.getByRole('button', { name: 'Columns' }).click();
    await page.getByRole('menuitem', { name: /^Frame rate/ }).click();

    const max = page.getByRole('menuitemcheckbox', { name: 'Max', exact: true });

    await expect(max).toHaveAttribute('aria-checked', 'true');
    await max.click();
    await expect(max).toHaveAttribute('aria-checked', 'false');
    await expect.poll(() => headings(page)).not.toContain('Max');
    expect(report.patches.at(-1)).toEqual({ columns: DEFAULT_COLUMNS.filter((key) => key !== 'max') });

    // Shown again, it goes back where it was, after the comment.
    await max.click();
    await expect.poll(() => headings(page)).toEqual(DEFAULT_NAMES);

    await page.keyboard.press('Escape');
    await page.getByRole('menuitem', { name: /^Sensors/ }).click();
    await page.getByRole('menuitemcheckbox', { name: 'GPU temperature' }).click();
    await expect.poll(async () => (await headings(page)).at(-1)).toBe('GPU temperature');
    expect(report.section.columns.at(-1)).toBe('gpuTemperature');

    await page.keyboard.press('Escape');
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Columns' }).click();
    await page.getByRole('menuitem', { name: 'Reset to the default columns' }).click();
    await expect.poll(() => headings(page)).toEqual(DEFAULT_NAMES);
    expect(report.patches.at(-1)).toEqual({ resetColumns: true });
  });

  test('a heading sorts by its column, up and then down, and its menu moves, hides and puts the order back', async ({ page }) => {
    const { library } = await open(page);
    const ids = ['record-4', 'record-1', 'record-7', 'record-2'];

    await choose(page, ids);
    await expect(table(page).locator('tbody tr')).toHaveCount(4);

    const chosen = ids.map((id) => library.records.find((record) => record.id === id)!);
    const averages = (records: typeof chosen) => records.map((record) => record.averageFps.toFixed(1));
    const heading = sortButton(page, 'Average fps');
    const cell = heading.locator('xpath=..');

    await heading.click();
    await expect(cell).toHaveAttribute('aria-sort', 'ascending');
    expect(await columnCells(page, 'Average')).toEqual(averages([...chosen].sort((a, b) => a.averageFps - b.averageFps)));
    await expect(page.locator('cx-page-header p')).toContainText('sorted by Average, lowest first');

    await heading.click();
    await expect(cell).toHaveAttribute('aria-sort', 'descending');
    expect(await columnCells(page, 'Average')).toEqual(averages([...chosen].sort((a, b) => b.averageFps - a.averageFps)));

    await heading.click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Order as chosen' }).click();
    await expect.poll(() => columnCells(page, 'Average')).toEqual(averages(chosen));

    // The keyboard opens the same menu.
    await heading.focus();
    await page.keyboard.press('Shift+F10');
    await page.getByRole('menuitem', { name: 'Move left' }).click();
    await expect.poll(async () => (await headings(page)).indexOf('Average')).toBe(DEFAULT_NAMES.indexOf('Average') - 1);

    await sortButton(page, 'Average fps').click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Hide column' }).click();
    await expect.poll(() => headings(page)).not.toContain('Average');
  });

  test('copies the table tab-separated, with its headings or without, as 1.x copies it', async ({ page, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    const { library } = await open(page, { section: { columns: ['comment', 'average', 'p1', 'cpuPower'] } });

    await choose(page, ['record-2', 'record-3']);
    await expect(table(page).locator('tbody tr')).toHaveCount(2);

    const rows = ['record-2', 'record-3'].map((id) => {
      const index = library.records.findIndex((record) => record.id === id);
      const values = rowValues(library.records[index], index);

      return [values['game'], values['comment'] ?? '', Number(values['average']).toFixed(1), Number(values['p1']).toFixed(1), values['cpuPower'] === null ? '' : Number(values['cpuPower']).toFixed(1)].join('\t');
    });

    await page.getByRole('button', { name: 'Copy' }).click();
    await page.getByRole('menuitem', { name: 'Copy with headings' }).click();
    await expect(page.getByText('Copied 2 rows with headings')).toBeVisible();

    // Windows hands the clipboard's text back with its own line ends.
    const clipboard = async () => (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, '\n');

    expect(await clipboard()).toBe(['Game Name\tComment\tAverage FPS\tP1 FPS\tCPU Power (W)', ...rows].join('\n') + '\n');

    await page.getByRole('button', { name: 'Copy' }).click();
    await page.getByRole('menuitem', { name: 'Copy the rows only' }).click();
    await expect(page.getByText('Copied 2 rows', { exact: true })).toBeVisible();
    expect(await clipboard()).toBe(rows.join('\n') + '\n');
  });

  test('saves the table as CSV, a comment with a comma in quotes', async ({ page }) => {
    const { library } = await open(page, { section: { columns: ['date', 'comment', 'average'], showAverageRow: true } });

    // record-1 carries "Run 1, preset Low".
    await choose(page, ['record-1', 'record-2']);
    await expect(table(page).locator('tbody tr')).toHaveCount(2);

    const download = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Save CSV' }).click();
    const file = await download;

    expect(file.suggestedFilename()).toMatch(/^capframex-report_\d{4}-\d{2}-\d{2}_\d{4}\.csv$/);

    const lines = readFileSync(await file.path(), 'utf8').split('\r\n');
    const [first, second] = [library.records[0], library.records[1]];
    const day = (iso: string) => {
      const date = new Date(iso);

      return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
    };

    expect(lines[0]).toBe('Game Name,Creation date,Comment,Average FPS');
    expect(lines[1]).toBe(`${first.gameName},${day(first.createdAt)},"Run 1, preset Low",${first.averageFps.toFixed(1)}`);
    expect(lines[2]).toBe(`${second.gameName},${day(second.createdAt)},,${second.averageFps.toFixed(1)}`);
    expect(lines[3]).toBe(`Average of 2,,,${(Math.round(((first.averageFps + second.averageFps) / 2) * 10) / 10).toFixed(1)}`);
  });

  test('the row of averages is a setting, stays below the rows, and leaves out a capture that cannot be read', async ({ page }) => {
    const { report } = await open(page);

    report.unreadable.add('record-2');
    await choose(page, ['record-1', 'record-2', 'record-4']);
    await expect(table(page).locator('tbody tr')).toHaveCount(3);
    await expect(table(page).locator('tfoot')).toHaveCount(0);

    // The unreadable capture keeps its row and says why.
    const failed = table(page).locator('tbody tr.failed');
    await expect(failed).toHaveCount(1);
    await expect(failed.locator('th')).toHaveAttribute('title', 'The capture could not be read.');

    await page.getByRole('switch', { name: 'Average row' }).click();
    await expect(table(page).locator('tfoot th')).toHaveText('Average of 2');
    expect(report.patches.at(-1)).toEqual({ showAverageRow: true });

    // Ordering the rows leaves it at the bottom.
    await sortButton(page, 'Average fps').click();
    await expect(table(page).locator('tfoot th')).toHaveText('Average of 2');
  });

  test('power from PMD asks the service again with the switch', async ({ page }) => {
    const { report } = await open(page);

    await choose(page, ['record-1', 'record-2']);
    await expect(table(page).locator('tbody tr')).toHaveCount(2);

    await page.getByRole('switch', { name: 'Power from PMD' }).click();
    await expect.poll(() => report.requests.at(-1)).toEqual({ ids: ['record-1', 'record-2'], usePmdValues: true });
    expect(report.patches.at(-1)).toEqual({ usePmdValues: true });
  });

  test('the table scrolls inside its frame from the keyboard, the heading row and the game staying in place', async ({ page }, testInfo) => {
    await open(page, { size: 60 });

    await card(page, 'record-1').click();
    await page.locator('cx-record-library [role="listbox"]').focus();
    await page.keyboard.press('Shift+End');
    await expect(table(page).locator('tbody tr')).toHaveCount(60);

    const region = page.getByRole('region', { name: 'Report of 60 captures' });

    await region.focus();
    await page.keyboard.press('End');
    for (let press = 0; press < 12; press++) {
      await page.keyboard.press('ArrowRight');
    }

    const scrolled = await region.evaluate((element) => ({ left: element.scrollLeft, top: element.scrollTop }));
    expect(scrolled.left).toBeGreaterThan(0);
    expect(scrolled.top).toBeGreaterThan(0);

    // What stays: the heading row at the top, the game at the left.
    const frame = (await region.boundingBox())!;
    const heading = (await table(page).locator('thead th').first().boundingBox())!;
    const game = (await table(page).locator('tbody tr').last().locator('th').boundingBox())!;

    expect(Math.round(heading.y)).toBe(Math.round(frame.y));
    expect(Math.round(game.x)).toBe(Math.round(frame.x));

    await expectNoViolations(page, testInfo, 'report-rows');
  });

  test('the column picker passes the accessibility check while it is open', async ({ page }, testInfo) => {
    await open(page);
    await choose(page, ['record-1', 'record-2']);
    await expect(table(page).locator('tbody tr')).toHaveCount(2);

    await page.getByRole('button', { name: 'Columns' }).click();
    await page.getByRole('menuitem', { name: /^Frame rate/ }).click();
    await expect(page.getByRole('menuitemcheckbox', { name: 'Median' })).toBeVisible();

    await expectNoViolations(page, testInfo, 'report-columns-menu');
  });
});

test.describe('report looks', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`${desktop}, ${theme}: nothing is cut off at 1280 x 800`, async ({ page }, testInfo) => {
        await open(page, { desktop: { desktop, titleBar: 'custom' }, theme, section: { showAverageRow: true } });

        await card(page, 'record-1').click();
        await page.locator('cx-record-library [role="listbox"]').focus();
        for (let press = 0; press < 17; press++) {
          await page.keyboard.press('Shift+ArrowDown');
        }
        await expect(table(page).locator('tbody tr')).toHaveCount(18);
        await sortButton(page, 'Average fps').click();
        await sortButton(page, 'Average fps').click();

        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        expect(overflow).toBe(0);

        // The table scrolls inside its frame; the workspace and the window do not.
        const workspace = await page.evaluate(() => {
          const element = document.querySelector('cx-report-view cx-workspace')!;

          return element.scrollHeight - element.clientHeight;
        });
        expect(workspace).toBe(0);

        const frame = (await page.locator('cx-report-table').boundingBox())!;
        expect(frame.y + frame.height).toBeLessThanOrEqual(800);
        await expect(page.getByRole('button', { name: 'Save CSV' })).toBeInViewport();
        await expect(table(page).locator('tfoot th')).toBeInViewport();

        await picture(page, testInfo, `report-${desktop}-${theme}`);

        await page.getByRole('region', { name: /^Report of/ }).evaluate((element) => {
          element.scrollLeft = 640;
          element.scrollTop = 90;
        });
        await picture(page, testInfo, `report-${desktop}-${theme}-scrolled`);

        await page.getByRole('button', { name: 'Columns' }).click();
        await page.getByRole('menuitem', { name: /^Frame rate/ }).click();
        await picture(page, testInfo, `report-${desktop}-${theme}-columns`);
      });
    }
  }
});

test.describe('report with 200 captures of every column', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('paints the answer, sorts, and scrolls without a stutter', async ({ page }, testInfo) => {
    test.setTimeout(120_000);

    const { report } = await open(page, { size: 200, section: { columns: COLUMNS.slice(1).map((column) => column.key), showAverageRow: true } });

    // Long enough that the request is still out when the observer is in place.
    report.delay = 300;

    await page.evaluate(() => {
      const timing = window as unknown as { cxRowsAt?: number; cxPaintAt?: number };
      const observer = new MutationObserver(() => {
        if (document.querySelectorAll('cx-report-table tbody tr').length === 200 && timing.cxRowsAt === undefined) {
          timing.cxRowsAt = performance.now();
          // The rendering update of a frame runs after its animation callbacks; a task queued in
          // one runs once that frame is drawn.
          requestAnimationFrame(() => setTimeout(() => (timing.cxPaintAt = performance.now())));
          observer.disconnect();
        }
      });

      observer.observe(document.body, { childList: true, subtree: true });
    });

    await card(page, 'record-1').click();
    await page.locator('cx-record-library [role="listbox"]').focus();
    await page.keyboard.press('Shift+End');
    await expect(table(page).locator('tbody tr')).toHaveCount(200);
    await expect(table(page).locator('thead th')).toHaveCount(40);
    await expect.poll(() => page.evaluate(() => (window as unknown as { cxPaintAt?: number }).cxPaintAt)).toBeDefined();

    const paint = await page.evaluate(() => {
      const timing = window as unknown as { cxRowsAt?: number; cxPaintAt?: number };
      const answers = performance.getEntriesByType('resource').filter((entry) => entry.name.endsWith('/api/report')) as PerformanceResourceTiming[];
      const answer = answers.at(-1)!;

      return { answered: answer.responseEnd, rows: timing.cxRowsAt!, painted: timing.cxPaintAt! };
    });

    const toRows = paint.rows - paint.answered;
    const toPaint = paint.painted - paint.answered;

    // Sorting: from the click to the rows moved (Angular's part) and to the drawn frame that shows
    // the new order (the browser's on top).
    const sorts: { moved: number; drawn: number }[] = [];

    // Every one changes the order: the first ascending, then down, then other columns.
    for (const name of ['Average fps', 'Average fps', 'P1 fps', 'Game', 'CPU power W']) {
      const heading = sortButton(page, name);

      sorts.push(
        await heading.evaluate(
          (button) =>
            new Promise<{ moved: number; drawn: number }>((resolve) => {
              // Angular moves the rows of a new order, which the observer sees as the body's
              // children changing; the frame after that is drawn once a task queued in its
              // animation callbacks runs.
              const body = document.querySelector('cx-report-table tbody')!;
              const started = performance.now();
              const observer = new MutationObserver(() => {
                const moved = performance.now() - started;

                observer.disconnect();
                requestAnimationFrame(() => setTimeout(() => resolve({ moved, drawn: performance.now() - started })));
              });

              observer.observe(body, { childList: true });
              (button as HTMLButtonElement).click();
            }),
        ),
      );
    }

    // Scrolling: across and down at a fling's speed, one step per frame.
    const scroll = await page.getByRole('region', { name: /^Report of/ }).evaluate(
      (element) =>
        new Promise<{ median: number; worst: number; slow: number; frames: number }>((resolve) => {
          const frames: number[] = [];
          const started = performance.now();
          let previous = started;

          const step = (now: number) => {
            frames.push(now - previous);
            const phase = (now - started) / 4000;

            // Right and back, then down and back, at about 2,000 and 3,000 px/s.
            element.scrollLeft = Math.abs(Math.sin(phase * Math.PI)) * (element.scrollWidth - element.clientWidth);
            element.scrollTop = Math.abs(Math.sin(phase * Math.PI * 0.5)) * (element.scrollHeight - element.clientHeight);
            previous = now;

            if (now - started < 8000) {
              requestAnimationFrame(step);
            } else {
              const sorted = frames.slice(1).sort((a, b) => a - b);

              resolve({
                median: 1000 / sorted[Math.floor(sorted.length / 2)],
                worst: sorted.at(-1) ?? 0,
                slow: sorted.filter((frame) => frame > 20).length,
                frames: sorted.length,
              });
            }
          };

          requestAnimationFrame(step);
        }),
    );

    const summary =
      `200 rows x 40 columns: answer to rows in the page ${toRows.toFixed(1)} ms, to the first frame ${toPaint.toFixed(1)} ms; ` +
      `sort to the rows moved ${sorts.map((time) => time.moved.toFixed(1)).join(', ')} ms, ` +
      `to the drawn frame ${sorts.map((time) => time.drawn.toFixed(1)).join(', ')} ms; ` +
      `scroll ${scroll.median.toFixed(1)} fps median over ${scroll.frames} frames, worst ${scroll.worst.toFixed(1)} ms, ${scroll.slow} over 20 ms`;

    console.log(summary);
    testInfo.annotations.push({ type: 'measurement', description: summary });

    // Measured on 2026-12-08 (headless Edge, 1280 x 800, a PC shared with two other test runs):
    // the rows in the page 75 to 190 ms after the answer, the frame that shows them 205 to 555 ms
    // after it; a new order moved by Angular within 9 to 38 ms and drawn after 100 to 290 ms - the
    // rest is the browser restyling and repainting 8,000 cells, sticky or not, fixed column widths
    // or not - and scrolling at the display's 60 fps without a frame over 20 ms. Scrolling does not
    // stutter, so the rows stay plain rather than virtual. Angular's part is held tight, because a
    // change that makes it worse - a function called per cell, say - shows there; the browser's
    // part varies with what else the machine does and is held to what would be noticed.
    expect(toRows).toBeLessThan(500);
    expect(toPaint).toBeLessThan(1000);
    expect(Math.max(...sorts.map((time) => time.moved))).toBeLessThan(60);
    expect(Math.max(...sorts.map((time) => time.drawn))).toBeLessThan(600);
    expect(scroll.median).toBeGreaterThanOrEqual(55);
    expect(scroll.slow).toBeLessThanOrEqual(5);
  });
});
