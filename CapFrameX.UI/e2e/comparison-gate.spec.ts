import { Page } from '@playwright/test';

import { comparisonService } from './comparison-fixture';
import { expect, test } from './gate-page';

/**
 * The open half of the chart gate (UI plan 2.5): an eight-run comparison in one chart.
 *
 * Measured as `chart-gate.spec.ts` measures the analysis chart - first paint from the moment the
 * data arrived to the moment the canvas carried it, the frame rate from the page's own frames while
 * the chart redraws, and a count of the chart's draws so an interaction that redrew nothing cannot
 * pass at 60 fps - but against stubbed captures: eight runs of a hundred thousand frames each are
 * not on every machine, and the gate is a statement about the chart, not about the files.
 *
 * Two interactions: a drag-zoom across the chart, which redraws every point once when released, and
 * a pan with the overview under it, which redraws on every step.
 */

const FIRST_PAINT_BUDGET_MS = 150;
const INTERACTION_BUDGET_FPS = 50;
const RUNS = 8;

/** Frames over 20 ms an interaction may have, as the record list's scroll measurement allows. */
const SLOW_FRAMES = 5;
const FRAMES = 100_000;

interface FrameRate {
  median: number;
  worstFrameMs: number;
  overTwentyMs: number;
  samples: number;
}

async function startSampling(page: Page): Promise<void> {
  await page.evaluate(() => {
    const frames: number[] = [];
    const sampler = window as unknown as { __frames: number[]; __sampling: boolean };

    sampler.__frames = frames;
    sampler.__sampling = true;

    let previous = performance.now();
    const tick = (now: number) => {
      frames.push(now - previous);
      previous = now;

      if (sampler.__sampling) {
        requestAnimationFrame(tick);
      }
    };

    requestAnimationFrame(tick);
  });
}

async function stopSampling(page: Page): Promise<FrameRate | null> {
  return page.evaluate(() => {
    const sampler = window as unknown as { __frames: number[]; __sampling: boolean };

    sampler.__sampling = false;

    const frames = sampler.__frames.slice(1);

    if (frames.length < 10) {
      return null;
    }

    const sorted = [...frames].sort((a, b) => a - b);

    return {
      median: 1000 / sorted[Math.floor(sorted.length / 2)],
      worstFrameMs: sorted.at(-1)!,
      overTwentyMs: frames.filter((frame) => frame > 20).length,
      samples: frames.length,
    };
  });
}

function draws(page: Page): Promise<number> {
  return page.evaluate(() => performance.getEntriesByName('cx-multi-chart-drawn').length);
}

test.describe('comparison chart gate', () => {
  test.setTimeout(180_000);

  test('eight runs of a hundred thousand frames paint quickly and stay smooth under a zoom and a pan', async ({ page }, testInfo) => {
    await comparisonService(page, {
      desktop: { desktop: 'windows', titleBar: 'custom' },
      count: RUNS,
      framesPerRecord: FRAMES,
    });

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/comparison?tab=frametimes');

    for (let index = 1; index <= RUNS; index++) {
      await page.locator(`cx-record-card[data-record-id="cmp-${index}"]`).click({ modifiers: index === 1 ? [] : ['Control'] });
    }

    await expect(page.locator('cx-record-library h2 .count')).toHaveText(`${RUNS} selected`);

    // The chart that carries all eight runs, identified by the points it drew.
    await expect
      .poll(
        () =>
          page.evaluate(
            () => ((performance.getEntriesByName('cx-multi-chart-drawn').at(-1) as PerformanceMark | undefined)?.detail?.points as number | undefined) ?? 0,
          ),
        { timeout: 120_000, message: 'the chart never drew the eight runs' },
      )
      .toBe(RUNS * FRAMES);

    const paint = await page.evaluate(() => {
      const drawn = performance.getEntriesByName('cx-multi-chart-drawn').at(-1) as PerformanceMark;
      const series = performance
        .getEntriesByType('resource')
        .filter((entry) => entry.name.includes('/series'))
        .map((entry) => (entry as PerformanceResourceTiming).responseEnd);

      return {
        afterDataMs: drawn.startTime - Math.max(...series),
        buildMs: drawn.detail.buildMs as number,
        requests: series.length,
      };
    });

    const shot = testInfo.outputPath('comparison-gate-8-runs.png');

    await page.screenshot({ path: shot });
    await testInfo.attach('comparison-gate-8-runs', { path: shot, contentType: 'image/png' });

    console.log(
      `first paint: ${paint.afterDataMs.toFixed(1)} ms after the last of ${paint.requests} series arrived ` +
        `(${paint.buildMs.toFixed(1)} ms building uPlot and drawing, ${RUNS} x ${FRAMES} points)`,
    );

    // Zoom: a drag across the plot, released, which rescales and redraws every point.
    const overlay = page.locator('cx-comparison-chart .u-over');
    const box = (await overlay.boundingBox())!;
    const y = box.y + box.height / 2;

    await startSampling(page);
    const beforeZoom = await draws(page);

    await page.mouse.move(box.x + box.width * 0.1, y);
    await page.mouse.down();

    for (let step = 1; step <= 40; step++) {
      await page.mouse.move(box.x + box.width * (0.1 + (0.6 * step) / 40), y);
    }

    await page.mouse.up();
    await page.waitForTimeout(500);

    const zoomRedraws = (await draws(page)) - beforeZoom;
    const zoom = await stopSampling(page);

    // Pan: the selection of the overview dragged across, a redraw per step.
    const selection = page.locator('cx-comparison-chart cx-chart-brush .selection');
    const brush = (await page.locator('cx-comparison-chart cx-chart-brush').boundingBox())!;
    const handle = (await selection.boundingBox())!;
    const startX = handle.x + handle.width / 2;
    const by = brush.y + brush.height / 2;

    await startSampling(page);
    const beforePan = await draws(page);

    await page.mouse.move(startX, by);
    await page.mouse.down();

    for (let step = 1; step <= 60; step++) {
      await page.mouse.move(startX + ((brush.x + brush.width * 0.85 - startX) * step) / 60, by);
    }

    for (let step = 1; step <= 60; step++) {
      await page.mouse.move(brush.x + brush.width * 0.85 - ((brush.width * 0.7) * step) / 60, by);
    }

    await page.mouse.up();
    await page.waitForTimeout(300);

    const panRedraws = (await draws(page)) - beforePan;
    const pan = await stopSampling(page);

    expect(zoom, 'no frames were rendered during the zoom').not.toBeNull();
    expect(pan, 'no frames were rendered during the pan').not.toBeNull();
    expect(zoomRedraws, 'the zoom never redrew the chart, so its frame rate measures nothing').toBeGreaterThan(0);
    expect(panRedraws, 'the pan never redrew the chart, so its frame rate measures nothing').toBeGreaterThan(10);

    for (const [name, rate, redraws] of [
      ['zoom', zoom!, zoomRedraws],
      ['pan', pan!, panRedraws],
    ] as const) {
      console.log(
        `${name}: ${rate.median.toFixed(1)} fps median over ${rate.samples} frames, worst frame ${rate.worstFrameMs.toFixed(1)} ms, ` +
          `${rate.overTwentyMs} frames over 20 ms, ${redraws} redraws`,
      );
    }

    expect(paint.afterDataMs).toBeLessThan(FIRST_PAINT_BUDGET_MS);
    expect(zoom!.median).toBeGreaterThanOrEqual(INTERACTION_BUDGET_FPS);
    expect(pan!.median).toBeGreaterThanOrEqual(INTERACTION_BUDGET_FPS);

    // The median hides a pan that misses every other frame - which is what eight stroked curves
    // did before they were drawn as filled columns - so the slow frames are counted as well.
    expect(pan!.overTwentyMs, 'frames over 20 ms while panning').toBeLessThanOrEqual(SLOW_FRAMES);
    expect(zoom!.overTwentyMs, 'frames over 20 ms while zooming').toBeLessThanOrEqual(SLOW_FRAMES);
  });
});
