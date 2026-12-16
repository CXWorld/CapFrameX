import { Page, TestInfo, expect, test } from '@playwright/test';

import { SAVED_RECORD_ID, stubAggregation } from './aggregation-stub';
import { expectNoViolations } from './axe';
import { LOOKS, Look, NARROW, expectAbove, expectNoSidewaysScroll, expectWhole, nameOf, stubOptionsOf } from './narrow';
import { StubOptions, stubService } from './stub-service';

/**
 * The aggregation view against a stubbed service: choosing captures in the library, the run table
 * with its outlier, a capture of another game, a set that cannot be aggregated, the options, saving
 * and opening the new record, accessibility, and its looks beside `aggregation.html`.
 */

test.use({ viewport: { width: 1280, height: 800 } });

/** Keeps a picture of the page with the run. */
async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

async function open(page: Page, options: StubOptions = {}) {
  await stubService(page, options);
  const service = await stubAggregation(page);

  await page.goto('/aggregation');
  await expect(page.locator('cx-record-card')).not.toHaveCount(0);

  return service;
}

/** Chooses captures by their boxes, in the order given. */
async function choose(page: Page, ...ids: string[]): Promise<void> {
  for (const id of ids) {
    await page.locator(`cx-record-card[data-record-id="${id}"] [data-check]`).click();
  }
}

const runs = (page: Page) => page.locator('cx-aggregation-runs tbody tr');
const tile = (page: Page, label: string) => page.locator('cx-aggregation-result').getByRole('group', { name: label, exact: true });

test.describe('aggregation', () => {
  test('an empty choice and a choice of one say what to do', async ({ page }) => {
    await open(page);

    await expect(page.locator('cx-page-header h1')).toHaveText('Aggregation');
    await expect(page.locator('cx-workspace')).toContainText('Choose the captures to aggregate in the list.');
    await expect(page.getByRole('button', { name: 'Save as new record' })).toBeDisabled();

    await choose(page, 'agg-1');

    await expect(runs(page)).toHaveCount(1);
    await expect(page.locator('cx-aggregation-result')).toContainText(
      'One capture is chosen. Choose at least one more of the same game: each capture is a run.',
    );
    await expect(page.getByRole('button', { name: 'Save as new record' })).toBeDisabled();
  });

  test('the chosen captures are runs with their three metrics, their deviation and the median', async ({ page }) => {
    const service = await open(page);

    await choose(page, 'agg-1', 'agg-2', 'agg-4');

    await expect(runs(page)).toHaveCount(3);
    await expect(page.locator('cx-page-header h1')).toHaveText('Cyberpunk 2077');
    await expect(page.locator('cx-page-header')).toContainText('Cyberpunk2077.exe');
    await expect(runs(page).nth(0)).toContainText('RT Ultra, DLSS Q');
    await expect(runs(page).nth(0)).toContainText('141.6');
    await expect(runs(page).nth(0)).toContainText('99.1');
    await expect(runs(page).nth(0)).toContainText('86.4');
    await expect(runs(page).nth(0)).toContainText('±0.0 %');
    await expect(runs(page).nth(1)).toContainText('−0.4 %');
    await expect(page.locator('cx-aggregation-runs .card-h')).toContainText('Median P1 · 99.1 fps');
    await expect(page.locator('cx-aggregation-runs thead')).toContainText('Δ P1');

    // In the order chosen; the options are the settings' until the view names one.
    expect(service.previews.at(-1)).toEqual({ recordIds: ['agg-1', 'agg-2', 'agg-4'] });

    await expect(tile(page, 'Average')).toContainText('141.6');
    await expect(tile(page, 'Runs')).toContainText('No outliers');
    await expect(page.getByRole('button', { name: 'Save as new record' })).toBeEnabled();
  });

  test('an outlier is marked, and the result is shown without it or with it', async ({ page }) => {
    const service = await open(page);

    await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4');

    const outlier = runs(page).nth(2);
    const asked = () => service.previews.length;

    await expect(outlier).toHaveClass(/outlier/);
    await expect(outlier).toContainText('−6.6 % · outlier');
    await expect(page.locator('cx-page-header')).toContainText('1 outlier on P1, beyond 3 %');
    await expect(page.locator('cx-aggregation-deviation .mark.bad')).toHaveCount(1);
    await expect(page.locator('cx-aggregation-deviation .mark:not(.bad)')).toHaveCount(3);

    await expect(page.locator('cx-aggregation-result .caption')).toContainText('3 of 4 runs');
    await expect(tile(page, 'Average')).toContainText('141.6');
    await expect(tile(page, 'Average')).toContainText('With outliers 140.4');
    await expect(tile(page, 'Runs')).toContainText('1 outlier left out');

    const before = asked();

    await page.getByRole('radio', { name: 'With outliers' }).click();

    await expect(page.locator('cx-aggregation-result .caption')).toContainText('all 4 runs');
    await expect(tile(page, 'Average')).toContainText('140.4');
    await expect(tile(page, 'Average')).toContainText('Without outliers 141.6');

    // Switching which result is shown asks the service nothing: both came with the preview.
    expect(asked()).toBe(before);
  });

  test('a capture of another game stays in the table, left out with the reason', async ({ page }) => {
    await open(page);

    await choose(page, 'agg-1', 'agg-7', 'agg-2');

    await expect(runs(page)).toHaveCount(3);
    await expect(runs(page).nth(1)).toHaveClass(/left-out/);
    await expect(runs(page).nth(1)).toContainText(
      'left out: Recorded from Starfield.exe, the first capture from Cyberpunk2077.exe. An aggregate holds the runs of one game.',
    );
    await expect(page.locator('cx-page-header')).toContainText('2 of 3 captures count');
    await expect(page.getByRole('button', { name: 'Save as new record' })).toBeEnabled();
  });

  test('a set that cannot be aggregated says why in the service\'s words, and cannot be saved', async ({ page }) => {
    await open(page);

    await choose(page, 'agg-7', 'agg-1');

    await expect(page.locator('cx-aggregation-result [role="status"]')).toHaveText(
      'Only one of the chosen captures counts. Aggregating needs at least two captures of one game.',
    );
    await expect(page.locator('cx-page-header h1')).toHaveText('Starfield');

    const save = page.getByRole('button', { name: 'Save as new record' });

    await expect(save).toBeDisabled();
    await expect(save).toHaveAttribute(
      'title',
      'Only one of the chosen captures counts. Aggregating needs at least two captures of one game.',
    );
  });

  test('a run leaves the aggregation by its button, which takes it out of the choice', async ({ page }) => {
    await open(page);

    await choose(page, 'agg-1', 'agg-2', 'agg-3');
    await expect(runs(page)).toHaveCount(3);

    await page.getByRole('button', { name: 'Remove RT Ultra, DLSS Q from the aggregation' }).nth(2).click();

    await expect(runs(page)).toHaveCount(2);
    await expect(page.locator('cx-record-card[data-record-id="agg-3"]')).toHaveAttribute('aria-selected', 'false');
    await expect(page.locator('cx-record-library h2')).toContainText('2 selected');

    await page.getByRole('button', { name: 'Clear', exact: true }).click();

    await expect(page.locator('cx-workspace')).toContainText('Choose the captures to aggregate in the list.');
  });

  test('an option asks for the numbers again and is kept in the settings', async ({ page }) => {
    const service = await open(page);

    await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4');
    await expect(runs(page).nth(2)).toHaveClass(/outlier/);

    await page.getByLabel('Outlier beyond').selectOption('9');

    await expect(runs(page).nth(2)).not.toHaveClass(/outlier/);
    await expect.poll(() => service.previews.at(-1)).toEqual({ recordIds: ['agg-1', 'agg-2', 'agg-3', 'agg-4'], outlierPercentage: 9 });
    await expect.poll(() => service.settingsPatches).toEqual([{ outlierPercentage: 9 }]);

    await page.getByRole('radio', { name: 'Average' }).click();
    await page.getByLabel('Third metric').selectOption('p5');

    await expect(page.locator('cx-aggregation-runs thead')).toContainText('Δ Avg');
    await expect(page.locator('cx-aggregation-runs thead')).toContainText('P5');
    await expect
      .poll(() => service.previews.at(-1))
      .toEqual({ recordIds: ['agg-1', 'agg-2', 'agg-3', 'agg-4'], outlierPercentage: 9, relatedMetric: 'average', thirdMetric: 'p5' });

    // The GPU-busy metrics are not offered: a run measured on frame times cannot give them.
    await expect(page.getByLabel('Second metric').locator('option')).toHaveText(['None', 'P5', 'P1', 'P0.2', 'P0.1', '1% low']);
  });

  test('saving writes a new record, names it, and opens it in Analysis', async ({ page }) => {
    const service = await open(page);

    await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4');
    await expect(tile(page, 'Runs')).toContainText('1 outlier left out');
    await expect(page.locator('cx-aggregation-save dl')).toContainText('3 captures, without the outlier');

    await page.getByRole('button', { name: 'Save as new record' }).click();

    const saved = page.locator('cx-aggregation-save .saved');

    await expect(saved).toContainText('3 runs aggregated');
    await expect(saved).toContainText('CapFrameX-Cyberpunk2077.exe-2026-11-20T151204.json');
    expect(service.saves).toEqual([{ recordIds: ['agg-1', 'agg-2', 'agg-3', 'agg-4'], includeOutliers: false }]);

    // The same runs again: the service names the record that holds them.
    await page.getByRole('button', { name: 'Save as new record' }).click();

    await expect(saved).toContainText("These runs are saved already, as 'CapFrameX-Cyberpunk2077.exe-2026-11-20T151204'.");

    await saved.getByRole('link', { name: 'Open in Analysis' }).click();

    // The analysis opens the new record: it asks for that record's detail.
    await expect(page).toHaveURL(/\/analysis/);
    await expect.poll(() => service.details).toContain(SAVED_RECORD_ID);
  });
});

test.describe('aggregation, accessibility', () => {
  test('axe finds nothing without a choice, with runs and an outlier, and with a set that cannot be aggregated', async ({ page }, testInfo) => {
    await open(page);
    await expectNoViolations(page, testInfo, 'aggregation-empty');

    await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4', 'agg-7');
    await expect(runs(page)).toHaveCount(5);
    await expectNoViolations(page, testInfo, 'aggregation-runs');

    await page.getByRole('button', { name: 'Save as new record' }).click();
    await expect(page.locator('cx-aggregation-save .saved')).toContainText('runs aggregated');
    await expectNoViolations(page, testInfo, 'aggregation-saved');

    await page.getByRole('button', { name: 'Clear', exact: true }).click();
    await choose(page, 'agg-7', 'agg-1');
    await expect(page.locator('cx-aggregation-result [role="status"]')).toBeVisible();
    await expectNoViolations(page, testInfo, 'aggregation-refused');
  });
});

test.describe('aggregation, a small window', () => {
  for (const look of LOOKS) {
    test(`narrow, ${nameOf(look)}: the runs keep their names, every run is shown, and the options go under them`, async ({ page }, testInfo) => {
      await narrowAggregation(page, testInfo, look);
    });
  }

  async function narrowAggregation(page: Page, testInfo: TestInfo, look: Look): Promise<void> {
    await page.setViewportSize(NARROW);
    await open(page, stubOptionsOf(look));
    await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4');
    await expect(runs(page)).toHaveCount(4);

    // The first column is what is left beside the numbers; beside the options nothing was.
    const name = (await runs(page).first().locator('td.capture').boundingBox())!;

    expect(name.width).toBeGreaterThan(160);
    await expectWhole(page.locator('cx-aggregation-runs thead th'));

    // The workspace scrolls here, so the table does not scroll inside it as well.
    const inside = await page.locator('cx-aggregation-runs .scroll').evaluate((element) => element.scrollHeight - element.clientHeight);

    expect(inside).toBeLessThanOrEqual(0);

    await expectAbove(page.locator('cx-aggregation-result'), page.locator('cx-aggregation-options'));
    await expectNoSidewaysScroll(page);
    await picture(page, testInfo, `aggregation-narrow-${look.desktop}-${look.theme}`);
  }

  test('short: the table of the runs never shrinks below three of them', async ({ page }) => {
    // Shorter than the cards need: before, the table gave way and showed a single run.
    await page.setViewportSize({ width: 1280, height: 600 });
    await open(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await page.locator('cx-record-library').getByRole('radio', { name: 'Game' }).click();
    await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4', 'agg-7');
    await expect(runs(page)).toHaveCount(5);

    const table = (await page.locator('cx-aggregation-runs .scroll').boundingBox())!;
    const third = (await runs(page).nth(2).boundingBox())!;

    expect(third.y + third.height).toBeLessThanOrEqual(table.y + table.height + 1);

    // The cards keep their places beside each other, and the result is reached by scrolling.
    const below = await page.locator('cx-workspace').evaluate((element) => element.scrollHeight - element.clientHeight);

    expect(below).toBeGreaterThan(0);
    await expectNoSidewaysScroll(page);
  });
});

test.describe('aggregation looks', () => {
  for (const desktop of ['windows', 'gnome', 'kde'] as const) {
    for (const theme of ['dark', 'light'] as const) {
      test(`${desktop}, ${theme}: as the mockup, nothing cut off at 1280 x 800`, async ({ page }, testInfo) => {
        await open(page, { desktop: { desktop, titleBar: desktop === 'kde' ? undefined : 'custom' }, theme });
        await page.locator('cx-record-library').getByRole('radio', { name: 'Game' }).click();
        await choose(page, 'agg-1', 'agg-2', 'agg-3', 'agg-4', 'agg-7');
        await expect(runs(page)).toHaveCount(5);
        await expect(page.locator('cx-aggregation-deviation .mark')).toHaveCount(4);
        await picture(page, testInfo, `aggregation-${desktop}-${theme}`);

        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

        expect(overflow).toBe(0);

        // Nothing below the window either: the workspace fits as the mockup does, without scrolling.
        const below = await page.locator('cx-workspace').evaluate((element) => element.scrollHeight - element.clientHeight);

        expect(below).toBe(0);

        // And nothing cut off inside the cards.
        const clipped = await page.evaluate(() =>
          [...document.querySelectorAll('cx-aggregation-runs .scroll, cx-aggregation-result .tile, cx-aggregation-save dd, cx-aggregation-options')]
            .filter((element) => element.scrollHeight > element.clientHeight + 1 || element.scrollWidth > element.clientWidth + 1)
            .map((element) => element.textContent?.trim().slice(0, 40)),
        );

        expect(clipped).toEqual([]);
      });
    }
  }
});
