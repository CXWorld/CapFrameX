import { Locator, Page, expect, test } from '@playwright/test';

import { stubLibrary } from './library-stub';
import { COLUMNS, ReportSection, stubReport } from './report-stub';
import { DesktopReport, stubService } from './stub-service';

/**
 * The report view against a stubbed service: the record library as its list, `POST /api/report`
 * and the settings' report section answered by `report-stub.ts`. This step: the measurement.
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
/** A heading's button, by its whole name: the column's name and its unit. */
function sortButton(page: Page, name: string): Locator {
  return table(page).getByRole('button', { name, exact: true });
}

function table(page: Page): Locator {
  return page.locator('cx-report-table table');
}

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
    // the rows in the page 85 to 190 ms after the answer, the frame that shows them 230 to 470 ms
    // after it; a new order moved by Angular within 9 to 29 ms and drawn after 100 to 290 ms - the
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
