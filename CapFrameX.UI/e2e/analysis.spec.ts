import { readFile } from 'node:fs/promises';

import { Download, Locator, Page, TestInfo, expect, test } from '@playwright/test';

import { analysisService } from './analysis-fixture';
import {
  LOOKS,
  NARROW,
  expectAbove,
  expectHeaderApart,
  expectNoSidewaysScroll,
  expectTabsReachable,
  expectWhole,
  nameOf,
  stubOptionsOf,
} from './narrow';

/**
 * The analysis workspace, driven the way a user drives it, against `analysis-fixture.ts`.
 *
 * What is checked is the view's side of the bargain: which requests it sends for a range, a run or
 * a metric, that the URL keeps them, and that what the service answers is what is shown. The
 * statistics themselves are the service's and are tested there.
 */

const SIZE = { width: 1280, height: 800 };

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

async function open(page: Page, path = '/analysis'): Promise<void> {
  await page.setViewportSize(SIZE);
  await page.goto(path);
  await expect(page.locator('cx-chart canvas').first()).toBeVisible();
  await expect(page.locator('cx-chart-brush')).toBeVisible();
}

/** A tile, by the metric it shows. */
function tile(page: Page, name: string): Locator {
  return page.locator('cx-metric-tiles').getByRole('group', { name, exact: true });
}

/** Drags a grip of the brush to a fraction of the brush's width. */
async function dragGrip(page: Page, grip: 'start' | 'end', to: number): Promise<void> {
  const brush = (await page.locator('cx-chart-brush').boundingBox())!;
  const handle = (await page.locator(`cx-chart-brush .grip.${grip}`).boundingBox())!;
  const y = brush.y + brush.height / 2;

  await page.mouse.move(handle.x + handle.width / 2, y);
  await page.mouse.down();
  await page.mouse.move(brush.x + brush.width * to, y, { steps: 8 });
  await page.mouse.up();
}

/** What the chart drew last, from the mark it leaves in the performance timeline. */
async function lastDraw(page: Page): Promise<{ points: number; series: number; yMin: number; yMax: number }> {
  return page.evaluate(() => (performance.getEntriesByName('cx-chart-drawn').at(-1) as PerformanceMark).detail);
}

function seriesRequests(requests: URL[]): URL[] {
  return requests.filter((url) => url.pathname.endsWith('/series'));
}

function analysisRequests(requests: URL[]): URL[] {
  return requests.filter((url) => url.pathname.endsWith('/analysis'));
}

test.describe('analysis', () => {
  test('the brush picks a part of the run, and setting it as the range recomputes the numbers', async ({ page }) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page);

    const average = tile(page, 'Average').locator('.value');
    const before = await average.textContent();
    const setRange = page.getByRole('button', { name: 'Set as analysis range' });

    await expect(setRange).toBeDisabled();

    // Zooming is a view, not an analysis: no request goes out for it.
    const asked = analysisRequests(service.requests).length;

    await dragGrip(page, 'end', 0.55);
    await dragGrip(page, 'start', 0.3);
    await expect(setRange).toBeEnabled();
    expect(analysisRequests(service.requests)).toHaveLength(asked);

    await setRange.click();

    await expect(page).toHaveURL(/record=record-1/);
    await expect(page).toHaveURL(/start=\d/);
    await expect(page).toHaveURL(/end=\d/);
    await expect(page.locator('cx-page-header')).toContainText(/Range \d+\.\d–\d+\.\d s/);
    await expect(average).not.toHaveText(before!);

    const last = analysisRequests(service.requests).at(-1)!;

    expect(Number(last.searchParams.get('start'))).toBeGreaterThan(0);
    expect(Number(last.searchParams.get('end'))).toBeGreaterThan(Number(last.searchParams.get('start')));
    await expect(setRange).toBeDisabled();
  });

  test('a range survives a reload, and resetting it analyses the whole run again', async ({ page }, testInfo) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page, '/analysis?record=record-1&start=5&end=12.5');

    await expect(page.locator('cx-page-header')).toContainText('Range 5.0–12.5 s');

    const asked = analysisRequests(service.requests).at(-1)!;

    expect(asked.searchParams.get('start')).toBe('5');
    expect(asked.searchParams.get('end')).toBe('12.5');

    await page.reload();
    await expect(page.locator('cx-page-header')).toContainText('Range 5.0–12.5 s');

    // The brush opens on the range: its selection covers that part of the run, not all of it.
    const brush = (await page.locator('cx-chart-brush').boundingBox())!;
    const selection = (await page.locator('cx-chart-brush .selection').boundingBox())!;

    expect(selection.width).toBeLessThan(brush.width * 0.5);
    await picture(page, testInfo, 'analysis-range');

    await page.getByRole('button', { name: 'Reset the analysis range' }).click();

    await expect(page).not.toHaveURL(/start=/);
    await expect(page.locator('cx-page-header')).not.toContainText('Range');
    expect(analysisRequests(service.requests).at(-1)!.searchParams.has('start')).toBe(false);
  });

  test('a drag across the chart zooms it and moves the brush, without new numbers', async ({ page }) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page);

    const asked = analysisRequests(service.requests).length;
    const overlay = (await page.locator('cx-chart .u-over').first().boundingBox())!;
    const y = overlay.y + overlay.height / 2;

    await page.mouse.move(overlay.x + overlay.width * 0.2, y);
    await page.mouse.down();
    await page.mouse.move(overlay.x + overlay.width * 0.4, y, { steps: 10 });
    await page.mouse.up();

    const brush = (await page.locator('cx-chart-brush').boundingBox())!;
    const selection = (await page.locator('cx-chart-brush .selection').boundingBox())!;

    expect(selection.width).toBeLessThan(brush.width * 0.4);
    await expect(page.getByRole('button', { name: 'Set as analysis range' })).toBeEnabled();
    expect(analysisRequests(service.requests)).toHaveLength(asked);
  });

  test('"Edit info" opens the editor of the record list, and what is saved shows in the header and the list', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });

    // The save is answered with the record as the fixture describes it, one field changed, and so
    // is every later question about it: the view has to ask again to show the new name.
    let detail: { summary: { gameName: string | null } } | null = null;
    let saved = false;

    await page.route(/\/api\/records\/[^/?]+$/, async (route) => {
      const request = route.request();

      if (request.method() === 'PATCH' && detail) {
        saved = true;
        detail = { ...detail, summary: { ...detail.summary, gameName: request.postDataJSON().gameName } };

        return route.fulfill({ json: detail });
      }

      return request.method() === 'GET' && saved ? route.fulfill({ json: detail }) : route.fallback();
    });

    const asked = page.waitForResponse(
      (response) => /\/api\/records\/[^/?]+$/.test(response.url()) && response.request().method() === 'GET',
    );

    await open(page);
    detail = await (await asked).json();

    const button = page.getByRole('button', { name: 'Edit info' });

    await button.click();

    const dialog = page.getByRole('dialog', { name: 'Edit info' });

    await expect(dialog).toBeVisible();
    await dialog.locator('input[name="gameName"]').fill('Cyberpunk 2077, patch 2.3');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toHaveCount(0);

    await expect(page.locator('cx-analysis-header h1')).toHaveText('Cyberpunk 2077, patch 2.3');
    await expect(page.locator('cx-record-library')).toContainText('Cyberpunk 2077, patch 2.3');
    await expect(button).toBeFocused();
  });
});

test.describe('analysis tiles', () => {
  test('a tile shows the rate with the frame time under it, and the adaptive deviation its window', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    await expect(page.locator('cx-metric-tiles').getByRole('group')).toHaveCount(5);
    await expect(tile(page, 'Average')).toContainText(/\d+\.\d fps/);
    await expect(tile(page, 'Average')).toContainText(/\d+\.\d ms/);
    await expect(tile(page, 'Adaptive std. dev.')).toContainText('window 500 ms');
  });

  test('the metric of a tile is chosen from a menu and kept in the settings', async ({ page }, testInfo) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });
    const patches: unknown[] = [];

    page.on('request', (request) => {
      if (request.method() === 'PATCH' && request.url().endsWith('/api/settings')) {
        patches.push(request.postDataJSON());
      }
    });

    await open(page);
    await page.getByRole('button', { name: 'P95: choose the metric of this tile' }).click();
    await expect(page.getByRole('menuitemradio', { name: 'P95' })).toHaveAttribute('aria-checked', 'true');
    await picture(page, testInfo, 'analysis-metric-menu');

    // A capture without GPU-busy times cannot give those metrics; they stay, disabled.
    await expect(page.getByRole('menuitemradio', { name: /GPU busy average/ })).toHaveAttribute('aria-disabled', 'true');

    await page.getByRole('menuitemradio', { name: 'P1', exact: true }).click();

    await expect(tile(page, 'P1')).toBeVisible();
    await expect(tile(page, 'P95')).toHaveCount(0);
    expect(patches.at(-1)).toEqual({
      analysis: { metrics: ['average', 'p1', 'onePercentLowAverage', 'zerodotOnePercentLowAverage', 'adaptiveStd'] },
    });
    expect(analysisRequests(service.requests).at(-1)!.searchParams.get('metrics')).toBe(
      'average,p1,onePercentLowAverage,zerodotOnePercentLowAverage,adaptiveStd',
    );

    // A metric already on another tile changes places with the one it replaces.
    await page.getByRole('button', { name: 'P1: choose the metric of this tile' }).click();
    await page.getByRole('menuitemradio', { name: 'Average', exact: true }).click();

    await expect(page.locator('cx-metric-tiles').getByRole('group').first()).toHaveAccessibleName('P1');
    expect(service.settings.analysis.metrics.slice(0, 2)).toEqual(['p1', 'average']);

    await page.reload();
    await expect(page.locator('cx-metric-tiles').getByRole('group').first()).toHaveAccessibleName('P1');
  });
});

test.describe('analysis cards', () => {
  test('the percentile bars read in frame rate or in the frame time statistics of 1.x', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    const bars = page.getByRole('list', { name: 'Percentiles in frames per second' });

    await expect(bars.getByRole('listitem')).toHaveCount(9);
    await expect(bars.getByRole('listitem').first()).toHaveAccessibleName(/^P99: \d+\.\d$/);
    await expect(bars.getByRole('listitem').last()).toHaveAccessibleName(/^0\.1% low: /);

    await page.getByRole('radio', { name: 'ms' }).click();

    const frametimes = page.getByRole('list', { name: 'Percentiles in milliseconds' });

    // P99 of the frame rate stands over the frame time P1, the 0.1% low over the slowest tenth
    // of a percent of the frames - as 1.x names them.
    await expect(frametimes.getByRole('listitem').first()).toHaveAccessibleName(/^P1: \d+\.\d$/);
    await expect(frametimes.getByRole('listitem').last()).toHaveAccessibleName(/^0\.1% High Average: /);
  });

  test('frame pacing says how long the capture was smooth, stuttering and slow', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    const pacing = page.locator('cx-card', { hasText: 'Frame pacing' });

    await expect(pacing).toContainText('98.6% smooth');
    await expect(pacing).toContainText(/Smooth\s*\d+\.\d s\s*98\.6 %/);
    await expect(pacing).toContainText(/Stuttering\s*\d+\.\d s\s*1\.0 %/);
    await expect(pacing).toContainText('Low FPS < 25');
    await expect(pacing).toContainText(/1 spike · largest \d+\.\d ms at \d+\.\d s/);
  });

  test('a capture without latency says so, and still shows what it has', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    const latency = page.locator('cx-card', { hasText: 'PC latency' });

    await expect(latency).toContainText(/\d+\.\d\s*ms average/);
    await expect(latency).toContainText('GPU busy6.4 ms');

    await page.locator('cx-record-card[data-record-id="record-2"]').click();

    await expect(latency).toContainText('n/a');
    await expect(latency).toContainText('This capture carries no PC latency');
    await expect(latency).not.toContainText('P99');
  });
});

test.describe('analysis chart options', () => {
  test('the frame time chart draws the moving average and the stutter threshold, each on its own switch', async ({ page }) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page);

    await expect(page.locator('cx-chart .tag')).toHaveText('Stutter threshold · 2.5 × average');
    expect((await lastDraw(page)).series).toBe(3);
    expect(seriesRequests(service.requests).at(-1)!.searchParams.get('kinds')).toBe('frametimes,movingaverage');

    const asked = seriesRequests(service.requests).length;

    await page.getByRole('switch', { name: 'Moving average' }).click();
    await expect.poll(async () => (await lastDraw(page)).series).toBe(2);

    // The threshold still needs the average, so nothing is asked again.
    expect(seriesRequests(service.requests)).toHaveLength(asked);

    await page.getByRole('switch', { name: 'Stutter threshold' }).click();
    await expect.poll(async () => (await lastDraw(page)).series).toBe(1);
    await expect(page.locator('cx-chart .tag')).toHaveCount(0);
    expect(seriesRequests(service.requests).at(-1)!.searchParams.get('kinds')).toBe('frametimes');
  });

  test('the y axis reads from zero, or fits the curve in view', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    expect((await lastDraw(page)).yMin).toBe(0);

    await page.getByRole('button', { name: 'Scale of the y axis' }).click();
    await page.getByRole('menuitemradio', { name: 'Fit to the curve in view' }).click();

    await expect(page.getByRole('button', { name: 'Scale of the y axis' })).toHaveText(/Y: Fit/);
    await expect.poll(async () => (await lastDraw(page)).yMin).toBeGreaterThan(0);

    // The frame rate is a curve over time too; the L-shape has no such choice.
    await page.getByRole('tab', { name: 'FPS' }).click();
    await expect(page.getByRole('switch', { name: 'Moving average' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Scale of the y axis' })).toBeVisible();
    await page.getByRole('tab', { name: 'L-shape' }).click();
    await expect(page.getByRole('button', { name: 'Scale of the y axis' })).toHaveCount(0);
  });

  test('the pointer reads the curves at the frame under it', async ({ page }, testInfo) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    const overlay = (await page.locator('cx-chart .u-over').first().boundingBox())!;

    await page.mouse.move(overlay.x + overlay.width * 0.3, overlay.y + overlay.height * 0.5);

    const readout = page.locator('cx-chart .readout');

    await expect(readout).toContainText(/\d+\.\d\d s/);
    await expect(readout).toContainText(/Frame time\s*\d+\.\d+ ms/);
    await expect(readout).toContainText('Moving average');
    await picture(page, testInfo, 'analysis-readout');
  });
});

test.describe('analysis synchronization tabs', () => {
  test('display times are drawn beside the frame times', async ({ page }) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page);
    await page.getByRole('tab', { name: 'Display times' }).click();

    await expect.poll(async () => (await lastDraw(page)).series).toBe(2);
    expect(seriesRequests(service.requests).at(-1)!.searchParams.get('kinds')).toBe('frametimes,displaychange');
    await expect(page.locator('cx-chart-brush')).toBeVisible();
  });

  test('input lag draws PresentMon latency and the estimate of 1.x between its bounds', async ({ page }, testInfo) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page);
    await page.getByRole('tab', { name: 'Input lag' }).click();

    await expect.poll(async () => (await lastDraw(page)).series).toBe(4);
    expect(seriesRequests(service.requests).at(-1)!.searchParams.get('kinds')).toBe('pclatency,inputlag');
    await expect(page.locator('cx-chart-toolbar')).toContainText('Estimate 18.2 ms');
    await expect(page.locator('cx-chart-toolbar')).toContainText('11.1–25.3 ms');
    await picture(page, testInfo, 'analysis-input-lag');
  });

  test('a capture without the data says why instead of drawing nothing', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page, '/analysis');
    await page.locator('cx-record-card[data-record-id="record-2"]').click();
    await expect(page.locator('cx-page-header')).toContainText('3,000 frames');

    await page.getByRole('tab', { name: 'Display times' }).click();
    await expect(page.locator('cx-analysis-chart')).toContainText('This capture has no display times');
    await expect(page.locator('cx-chart-brush')).toHaveCount(0);

    await page.getByRole('tab', { name: 'Input lag' }).click();
    await expect(page.locator('cx-analysis-chart')).toContainText('neither PresentMon');
    await expect(page.locator('cx-chart-toolbar')).not.toContainText('Estimate');
  });
});

test.describe('analysis chips', () => {
  test('the chips keep to one row, and "+n" stands for the rest', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    const chips = page.locator('cx-analysis-chips .row');
    const more = chips.getByRole('button', { name: /more:/ });

    await expect(more).toBeVisible();

    const shown = await chips.locator('cx-chip').count();
    const hidden = Number((await more.textContent())!.trim().slice(1));

    expect(shown + hidden).toBe(8);
    await expect(more).toHaveAttribute('title', /ReBAR · HAGS · Game Mode$/);

    // One row: every chip and the "+n" on the same line.
    const boxes = await chips.locator('cx-chip, button').evaluateAll((elements) => elements.map((element) => element.getBoundingClientRect().top));

    expect(new Set(boxes).size).toBe(1);

    await more.click();
    await expect(chips.locator('cx-chip')).toHaveCount(8);
    await chips.getByRole('button', { name: 'Less' }).click();
    await expect(chips.locator('cx-chip')).toHaveCount(shown);
  });
});

test.describe('analysis, a narrow window', () => {
  for (const look of LOOKS) {
    test(`${nameOf(look)}: the chart tools go under the tabs instead of over them, and the frame pacing keeps its names`, async ({ page }, testInfo) => {
      await analysisService(page, stubOptionsOf(look));
      await open(page);

      const row = page.locator('cx-tab-row');
      const tabs = page.getByRole('tablist', { name: 'Analysis charts' });
      const tools = page.locator('cx-chart-toolbar');

      // At 1280 the tools sit at the end of the tab row, level with the tabs, as the mockup has them.
      await expect(row).not.toHaveClass(/stacked/);
      await expectTabsReachable(page, 'Analysis charts');
      await expectHeaderApart(page);

      const level = { tabs: (await tabs.boundingBox())!, tools: (await tools.boundingBox())! };

      expect(level.tools.y + level.tools.height).toBeLessThanOrEqual(level.tabs.y + level.tabs.height);

      await page.setViewportSize(NARROW);
      await expect(row).toHaveClass(/stacked/);
      await expectTabsReachable(page, 'Analysis charts');
      await expectAbove(tabs, tools);

      // The window's header holds its search beside the state of the service, not under it.
      await expectHeaderApart(page);

      // Every tab opens with a click, the two that lay under the switches too.
      await page.getByRole('tab', { name: 'Input lag' }).click();
      await expect(page.getByRole('tab', { name: 'Input lag' })).toHaveAttribute('aria-selected', 'true');
      await page.getByRole('tab', { name: 'Frame times' }).click();

      await expectWhole(page.locator('cx-analysis-cards .kv .name'));
      await expectNoSidewaysScroll(page);
      await picture(page, testInfo, `analysis-narrow-${look.desktop}-${look.theme}`);
    });
  }
});

test.describe('analysis export', () => {
  /** Chooses an entry of the Export menu and waits for the file it hands to the browser. */
  async function exportFile(page: Page, entry: string): Promise<{ download: Download; content: Buffer }> {
    await page.getByRole('button', { name: 'Export', exact: true }).click();

    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: entry }).click()]);

    return { download, content: await readFile((await download.path())!) };
  }

  test('the chart is saved as a picture of what is on screen', async ({ page }, testInfo) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await expect(page.getByRole('menuitem')).toHaveText(['Chart as PNG', 'Run as CSV', 'Record as JSON', 'Capture file for CapFrameX', 'Share…', 'Copy statistics']);
    await picture(page, testInfo, 'analysis-export-menu');
    await page.keyboard.press('Escape');

    const { download, content } = await exportFile(page, 'Chart as PNG');

    expect(download.suggestedFilename()).toMatch(/^Cyberpunk-2077_2026-11-\d\d_\d{4}\.png$/);
    expect(content.subarray(1, 4).toString('ascii')).toBe('PNG');
    expect(content.length).toBeGreaterThan(10_000);
    await expect(page.locator('cx-export-menu .status')).toContainText('Saved Cyberpunk-2077');
  });

  test('the analysed run is saved as CSV, one row per frame', async ({ page }) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page, '/analysis?record=record-1&run=2');

    const { download, content } = await exportFile(page, 'Run as CSV');
    const lines = content.toString('utf8').trimEnd().split('\r\n');

    expect(download.suggestedFilename()).toMatch(/_run-2\.csv$/);
    expect(lines[0]).toBe('TimeInSeconds,MsBetweenPresents,MsBetweenDisplayChange,MsPCLatency');
    expect(lines).toHaveLength(2300 + 1);

    const asked = service.requests.filter((url) => url.pathname.endsWith('/series')).at(-1)!;

    expect(asked.searchParams.get('run')).toBe('1');
    expect(asked.searchParams.get('kinds')).toBe('frametimes,displaychange,pclatency');
  });

  test('the record is saved as JSON with its analysis and its frames', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page, '/analysis?record=record-1&start=5&end=12.5');

    const { download, content } = await exportFile(page, 'Record as JSON');
    const json = JSON.parse(content.toString('utf8'));

    expect(download.suggestedFilename()).toMatch(/_5\.0-12\.5s\.json$/);
    expect(json.record.summary.id).toBe('record-1');
    expect(json.range).toEqual({ start: 5, end: 12.5 });
    expect(json.analysis.window.startSeconds).toBe(5);
    expect(json.frames.frametimes).toHaveLength(7200);
  });

  test('the statistics go to the clipboard, a line each', async ({ page }) => {
    await page.context().grantPermissions(['clipboard-read', 'clipboard-write']);
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await page.getByRole('menuitem', { name: 'Copy statistics' }).click();

    await expect(page.locator('cx-export-menu .status')).toHaveText('Statistics copied');

    const text = await page.evaluate(() => navigator.clipboard.readText());

    expect(text).toMatch(/^Average\t\d+\.\d fps\t\d+\.\d ms$/m);
    expect(text).toMatch(/^Adaptive std\. dev\.\t/m);
    expect(text).toMatch(/^Smooth\t98\.6 %\t\d+\.\d s$/m);
    expect(text).toMatch(/^PC latency average\t\d+\.\d ms$/m);
  });
});

test.describe('analysis runs', () => {
  test('a record of several runs opens on all of them, and one can be chosen', async ({ page }, testInfo) => {
    const service = await analysisService(page, { desktop: { desktop: 'windows' } });

    await open(page);

    const header = page.locator('cx-page-header');
    const chooser = page.getByRole('button', { name: 'Choose the run to analyse' });

    await expect(chooser).toHaveText(/All 3 runs/);
    expect(analysisRequests(service.requests).at(-1)!.searchParams.has('run')).toBe(false);

    await chooser.click();
    await expect(page.getByRole('menuitemradio', { name: /All 3 runs together/ })).toHaveAttribute('aria-checked', 'true');
    await picture(page, testInfo, 'analysis-runs');
    await page.getByRole('menuitemradio', { name: /Run 2/ }).click();

    await expect(page).toHaveURL(/record=record-1/);
    await expect(page).toHaveURL(/run=2/);
    await expect(chooser).toHaveText(/Run 2 of 3/);
    await expect(header).toContainText('2,300 frames');

    // The service counts runs from zero; the link counts them as people do.
    const analysis = analysisRequests(service.requests).at(-1)!;
    const series = service.requests.filter((url) => url.pathname.endsWith('/series')).at(-1)!;

    expect(analysis.searchParams.get('run')).toBe('1');
    expect(series.searchParams.get('run')).toBe('1');

    await page.reload();
    await expect(chooser).toHaveText(/Run 2 of 3/);

    await chooser.click();
    await page.getByRole('menuitemradio', { name: /All 3 runs together/ }).click();
    await expect(page).not.toHaveURL(/run=/);
    await expect(header).toContainText('7,200 frames');
  });

  test('choosing a run starts it without the range of another one', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page, '/analysis?record=record-1&start=5&end=12');

    await page.getByRole('button', { name: 'Choose the run to analyse' }).click();
    await page.getByRole('menuitemradio', { name: /Run 3/ }).click();

    await expect(page).toHaveURL(/run=3/);
    await expect(page).not.toHaveURL(/start=/);
  });

  test('a record of one run has nothing to choose, and another record opens whole', async ({ page }) => {
    await analysisService(page, { desktop: { desktop: 'windows' } });
    await open(page, '/analysis?record=record-1&run=2');

    await page.locator('cx-record-card[data-record-id="record-2"]').click();

    await expect(page).not.toHaveURL(/run=/);
    await expect(page.getByRole('button', { name: 'Choose the run to analyse' })).toHaveCount(0);
    await expect(page.locator('cx-page-header')).toContainText('3,000 frames');
  });
});

test.describe('analysis looks', () => {
  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`${desktop}, ${theme}: nothing is cut off at 1280 x 800`, async ({ page }, testInfo) => {
        await analysisService(page, { desktop: { desktop, titleBar: 'custom' }, theme });
        await open(page);
        await expect(tile(page, 'Average')).toBeVisible();

        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

        expect(overflow).toBe(0);

        // Nothing below the window either: the workspace fits as the mockup does, without scrolling.
        const below = await page.evaluate(() => {
          const workspace = document.querySelector('cx-workspace')!;

          return workspace.scrollHeight - workspace.clientHeight;
        });

        expect(below).toBe(0);
        await picture(page, testInfo, `analysis-${desktop}-${theme}`);
      });
    }
  }
});
