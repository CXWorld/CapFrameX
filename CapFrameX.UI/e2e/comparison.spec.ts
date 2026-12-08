import { Locator, Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { comparisonService } from './comparison-fixture';

/**
 * The comparison view, driven the way a user drives it, against `comparison-fixture.ts`.
 *
 * What is checked is the view's side: which records it compares and in which colours, what it asks
 * the service, what it shows of the answers, and what it saves. The statistics are the service's
 * and are tested there.
 */

const SIZE = { width: 1280, height: 800 };

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

function card(page: Page, id: string): Locator {
  return page.locator(`cx-record-card[data-record-id="${id}"]`);
}

function rows(page: Page): Locator {
  return page.locator('cx-comparison-records li');
}

/** Opens the view and chooses records the way a user does: a click, then Ctrl+click for the rest. */
async function choose(page: Page, ...ids: string[]): Promise<void> {
  for (const [index, id] of ids.entries()) {
    await card(page, id).click({ modifiers: index === 0 ? [] : ['Control'] });
  }

  await expect(page.locator('cx-record-library h2 .count')).toHaveText(`${ids.length} selected`);
}

/** What the comparison's chart drew last, from the mark it leaves in the performance timeline. */
async function lastDraw(page: Page): Promise<{ points: number; series: number; buildMs: number } | undefined> {
  return page.evaluate(() => (performance.getEntriesByName('cx-multi-chart-drawn').at(-1) as PerformanceMark | undefined)?.detail);
}

async function open(page: Page, path = '/comparison'): Promise<void> {
  await page.setViewportSize(SIZE);
  await page.goto(path);
  await expect(card(page, 'cmp-1')).toBeVisible();
}

test.describe('comparison', () => {
  test('chosen captures appear in the order chosen, each in the colour it has in the list', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();

    await choose(page, 'cmp-1', 'cmp-3', 'cmp-2');

    await page.getByRole('button', { name: /^Sort: / }).click();
    await page.getByRole('menuitemradio', { name: 'Order chosen' }).click();
    await expect(rows(page).locator('b')).toHaveText(['8P + 16E', '8P + 0E', '8P + 8E']);
    await expect(page.locator('cx-comparison-header')).toContainText('Cyberpunk 2077 · 3 captures · Core Ultra 9 285K, Radeon RX 7900 XTX');

    // The swatch of a row and the box of its card in the list are the same colour.
    for (const [index, id] of ['cmp-1', 'cmp-3', 'cmp-2'].entries()) {
      const swatch = await rows(page).nth(index).locator('.swatch').evaluate((element) => getComputedStyle(element).backgroundColor);
      const series = await page.evaluate((n) => {
        const probe = document.createElement('i');
        probe.style.color = `var(--cx-series-${n})`;
        document.body.append(probe);
        const color = getComputedStyle(probe).color;
        probe.remove();

        return color;
      }, index + 1);

      expect(swatch, id).toBe(series);
      await expect(card(page, id)).toHaveAttribute('aria-selected', 'true');
    }
  });

  test('the label menu chooses what names the captures, and a capture without that fact keeps a name', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);
    await choose(page, 'cmp-1', 'cmp-8');

    // Doom has no comment: it is named by when it was taken rather than by nothing. It has the
    // higher frame rate, so it comes first.
    await expect(rows(page).nth(1).locator('b')).toHaveText('8P + 16E');
    await expect(rows(page).nth(0).locator('b')).toHaveText(/^\d+ \w{3} 2026, \d\d:\d\d$/);

    // Captures of two games: the game moves into the line under the label.
    await expect(rows(page).nth(0).locator('.meta')).toContainText('Doom: The Dark Ages');

    await page.getByRole('button', { name: /^Label: Comment/ }).click();
    await page.getByRole('menuitemradio', { name: 'GPU', exact: true }).first().click();
    await expect(rows(page).locator('b')).toHaveText(['GeForce RTX 5090', 'Radeon RX 7900 XTX']);

    await page.getByRole('button', { name: /^Label: GPU/ }).click();
    await page.getByRole('menu').getByRole('group').nth(1).getByRole('menuitemradio', { name: 'GPU driver' }).click();
    await expect(rows(page).locator('b')).toHaveText(['GeForce RTX 5090 · 25.10.2', 'Radeon RX 7900 XTX · 25.11.1']);
    await expect(page.getByRole('button', { name: /^Label: GPU, GPU driver/ })).toBeVisible();
  });

  test('a capture can be named for the comparison, taken out, and every capture cleared', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);
    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3');

    await page.getByRole('button', { name: 'More for 8P + 8E' }).click();
    await page.getByRole('menuitem', { name: 'Rename in this comparison…' }).click();

    const dialog = page.getByRole('dialog', { name: 'Name this capture' });

    await dialog.getByLabel('Name in this comparison').fill('Half the E-cores');
    await dialog.getByRole('button', { name: 'Rename' }).click();
    await expect(dialog).toHaveCount(0);
    await expect(rows(page).locator('b')).toHaveText(['8P + 16E', 'Half the E-cores', '8P + 0E']);

    // A right click on the row opens the same menu.
    await rows(page).nth(0).click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Remove from the comparison' }).click();
    await expect(rows(page).locator('b')).toHaveText(['Half the E-cores', '8P + 0E']);
    await expect(card(page, 'cmp-1')).toHaveAttribute('aria-selected', 'false');

    await page.getByRole('button', { name: 'Clear the selection' }).click();
    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();
  });

  test('the bars show the metrics of the comparison, ordered as asked, against the baseline', async ({ page }) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows' } });

    await open(page);
    await choose(page, 'cmp-4', 'cmp-1', 'cmp-2');

    // Highest first metric first; the baseline is the capture chosen first.
    await expect(rows(page).locator('b')).toHaveText(['8P + 16E', '8P + 8E', '6P + 0E']);
    await expect(rows(page).nth(2).locator('.badge')).toHaveText('baseline');
    await expect(rows(page).nth(0).locator('.badge')).toHaveText(/^\+\d+\.\d %$/);
    await expect(rows(page).nth(0).locator('.badge')).toHaveClass(/good/);
    await expect(rows(page).nth(0).locator('.bar')).toHaveCount(3);
    await expect(rows(page).nth(0).locator('.bar').first()).toContainText(/Average\s*\d+\.\d/);

    // Every record's numbers come from its own analysis, without outlier removal, as 1.x compares.
    const asked = service.requests.filter((url) => url.pathname.endsWith('/analysis'));

    expect(new Set(asked.map((url) => url.pathname))).toEqual(
      new Set(['/api/records/cmp-4/analysis', '/api/records/cmp-1/analysis', '/api/records/cmp-2/analysis']),
    );
    expect(asked.every((url) => url.searchParams.get('metrics') === 'average,p1,p0dot2')).toBe(true);
    expect(asked.every((url) => url.searchParams.get('outliers') === 'None')).toBe(true);

    const sortBy = async (entry: string) => {
      await page.getByRole('button', { name: /^Sort: / }).click();
      await page.getByRole('menuitemradio', { name: entry }).click();
    };

    await sortBy('Lowest first');
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 8E', '8P + 16E']);

    await sortBy('Order chosen');
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 16E', '8P + 8E']);

    // Labels sort as 1.x's alphanumeric comparer does: 8E before 16E.
    await sortBy('Comment');
    await sortBy('A to Z');
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 8E', '8P + 16E']);

    await page.getByRole('button', { name: /^Baseline: 6P \+ 0E/ }).click();
    await page.getByRole('menuitemradio', { name: '8P + 16E' }).click();
    await expect(rows(page).nth(2).locator('.badge')).toHaveText('baseline');
    await expect(rows(page).nth(0).locator('.badge')).toHaveText(/^−2\d\.\d %$/);
    await expect(rows(page).nth(0).locator('.badge')).toHaveClass(/bad/);

    // The row's own menu makes a capture the baseline too.
    await page.getByRole('button', { name: 'More for 8P + 8E' }).click();
    await page.getByRole('menuitem', { name: 'Use as baseline' }).click();
    await expect(rows(page).nth(1).locator('.badge')).toHaveText('baseline');
  });

  test('metrics are taken out and added, and the numbers asked for again', async ({ page }) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows' } });

    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');

    const chips = page.getByRole('group', { name: 'Metrics of the comparison' });

    await chips.getByRole('button', { name: 'Remove 0.2% percentile' }).click();
    await expect(rows(page).nth(0).locator('.bar')).toHaveCount(2);
    await expect.poll(() => service.requests.at(-1)?.searchParams.get('metrics')).toBe('average,p1');

    await chips.getByRole('button', { name: 'Add metric' }).click();
    // A metric shown already is not offered again, nor one of the GPU's busy time.
    await expect(page.getByRole('menuitem', { name: 'Average', exact: true })).toHaveCount(0);
    await expect(page.getByRole('menuitem', { name: 'GPU Active Average' })).toHaveCount(0);
    await page.getByRole('menuitem', { name: 'Median' }).click();

    await expect(chips).toContainText('Median');
    await expect(rows(page).nth(0).locator('.bar')).toHaveCount(3);
    await expect(chips.getByRole('button', { name: 'Add metric' })).toHaveCount(0);
    await expect
      .poll(() => service.requests.filter((url) => url.pathname.endsWith('/analysis')).at(-1)?.searchParams.get('metrics'))
      .toBe('average,p1,median');

    // An order by the third metric falls back to the first once the third is gone.
    await page.getByRole('button', { name: /^Sort: / }).click();
    await page.getByRole('menuitemradio', { name: /Third metric/ }).click();
    await expect(page.getByRole('button', { name: /^Sort: third metric/ })).toBeVisible();
    await chips.getByRole('button', { name: 'Remove Median' }).click();
    await expect(page.getByRole('button', { name: /^Sort: first metric/ })).toBeVisible();
  });

  test('the tabs draw every capture in its colour, and the URL keeps the tab', async ({ page }, testInfo) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });

    await open(page);
    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');

    // The bars come with the frame times of the four captures under them.
    await expect.poll(() => lastDraw(page).then((draw) => draw?.series)).toBe(4);
    expect(service.requests.filter((url) => url.pathname.endsWith('/series'))).toHaveLength(4);

    const tabs = page.getByRole('tablist', { name: 'Comparison views' });

    await tabs.getByRole('tab', { name: 'L-shape' }).click();
    await expect(page).toHaveURL(/\/comparison\?tab=lshape$/);
    await expect(page.locator('cx-comparison-chart h4')).toHaveText('L-shape');
    await expect.poll(() => lastDraw(page).then((draw) => draw?.points)).toBe(4 * 50);
    await picture(page, testInfo, 'comparison-lshape');

    await page.reload();
    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');
    await expect(tabs.getByRole('tab', { name: 'L-shape' })).toHaveAttribute('aria-selected', 'true');

    await tabs.getByRole('tab', { name: 'Distribution' }).click();
    await expect(page).toHaveURL(/tab=distribution/);
    await expect.poll(() => lastDraw(page).then((draw) => draw?.points)).toBe(4 * 30);

    // Back from another view through the rail, the comparison opens on the tab it was left on.
    await page.getByRole('link', { name: 'Analysis' }).click();
    await page.getByRole('link', { name: 'Compare' }).click();
    await expect(page).toHaveURL(/tab=distribution/);

    await tabs.getByRole('tab', { name: 'Bars' }).click();
    await expect(page).toHaveURL(/\/comparison$/);

    // Frames are read where a tab draws them, once per visit of the view, not again for every tab:
    // four for the bars at the start, none for the L-shape and the distribution, four for the bars
    // after the reload.
    await expect.poll(() => lastDraw(page).then((draw) => draw?.series)).toBe(4);
    expect(service.requests.filter((url) => url.pathname.endsWith('/series') && url.search === '?kinds=frametimes')).toHaveLength(8);
  });

  test('frame times and frame rate over time, and a range that cuts every capture', async ({ page }, testInfo) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });

    await open(page, '/comparison?tab=frametimes');
    await choose(page, 'cmp-1', 'cmp-4');

    const chart = page.locator('cx-comparison-chart');

    await expect(chart.locator('h4')).toHaveText('Frame times');
    await expect.poll(() => lastDraw(page).then((draw) => draw?.series)).toBe(2);
    await expect(chart.locator('cx-chart-brush')).toBeVisible();

    await page.getByRole('radio', { name: 'FPS' }).click();
    await expect(chart.locator('h4')).toHaveText('Frame rate');
    await expect(chart.locator('.y-unit')).toHaveText('fps');

    // The pointer reads every curve at its own frame.
    const plot = (await chart.locator('.u-over').boundingBox())!;

    await page.mouse.move(plot.x + plot.width * 0.4, plot.y + plot.height / 2);
    await expect(chart.locator('.readout .line')).toHaveCount(2);
    await expect(chart.locator('.readout')).toContainText('8P + 16E');

    const setRange = page.getByRole('button', { name: 'Set as range' });

    await expect(setRange).toBeDisabled();

    // A drag across the chart zooms; setting it as the range asks every record for that stretch.
    await page.mouse.move(plot.x + plot.width * 0.25, plot.y + plot.height / 2);
    await page.mouse.down();
    await page.mouse.move(plot.x + plot.width * 0.6, plot.y + plot.height / 2, { steps: 8 });
    await page.mouse.up();
    await expect(setRange).toBeEnabled();
    await setRange.click();

    await expect(page.locator('cx-comparison-header')).toContainText(/Range \d+\.\d–\d+\.\d s/);

    const ranged = () =>
      service.requests.filter((url) => url.pathname.endsWith('/analysis') && url.searchParams.has('start'));

    await expect.poll(() => new Set(ranged().map((url) => url.pathname)).size).toBe(2);

    const start = Number(ranged().at(-1)!.searchParams.get('start'));
    const end = Number(ranged().at(-1)!.searchParams.get('end'));

    expect(start).toBeGreaterThan(5);
    expect(end).toBeLessThan(55);
    expect(ranged().every((url) => url.searchParams.get('start') === String(start))).toBe(true);
    await picture(page, testInfo, 'comparison-frametimes');

    await page.getByRole('button', { name: 'Reset the range' }).click();
    await expect(page.locator('cx-comparison-header')).not.toContainText('Range');
  });

  test('the table lists every capture by metric, with the difference to the baseline', async ({ page }, testInfo) => {
    await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await open(page);
    await choose(page, 'cmp-4', 'cmp-1', 'cmp-2');

    // Under the bars: the baseline's values, the differences of the others.
    const differences = page.getByRole('table', { name: 'Against the baseline' });

    await expect(differences.getByRole('columnheader')).toHaveText(['Capture', 'Avg', 'P1', 'P0.2', 'Stutter']);
    await expect(differences.getByRole('row', { name: /6P \+ 0E/ }).getByRole('cell').first()).toHaveText(/^\s*\d+\.\d\s*$/);
    await expect(differences.getByRole('row', { name: /8P \+ 16E/ }).getByRole('cell').first()).toHaveText(/^\s*\+\d+\.\d %\s*$/);

    // Every capture in its own table, beyond the eight a chart draws.
    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4', 'cmp-5', 'cmp-6', 'cmp-7', 'cmp-8', 'cmp-9', 'cmp-10');

    await expect(page.locator('cx-record-library h2 .count')).toHaveText('10 selected');
    await expect(page.locator('cx-comparison-chart .legend .more')).toHaveText('+2 in the table');

    await page.getByRole('tablist', { name: 'Comparison views' }).getByRole('tab', { name: 'Table' }).click();
    await expect(page).toHaveURL(/tab=table/);

    const table = page.getByRole('table', { name: 'Captures by metric' });

    await expect(table.getByRole('row')).toHaveCount(11);
    await expect(table.getByRole('columnheader')).toHaveText(['Capture', 'Avg', 'P1', 'P0.2', 'Stutter', 'Frames']);
    await expect(table.getByRole('row', { name: /S\.T\.A\.L\.K\.E\.R\. 2|Dust II/ }).first().getByRole('cell').first()).toContainText(/\d+\.\d\s*[+−]\d+\.\d %/);
    await expect(table.getByRole('row', { name: /baseline/ })).toHaveCount(1);
    await picture(page, testInfo, 'comparison-table');
  });

  test('accessibility, with captures chosen and without', async ({ page }, testInfo) => {
    await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' }, theme: 'dark' });
    await open(page);
    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();
    await expectNoViolations(page, testInfo, 'comparison-empty');

    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');
    await expectNoViolations(page, testInfo, 'comparison-chosen');
  });
});

test.describe('comparison looks', () => {
  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`${desktop}, ${theme}: nothing is cut off at 1280 x 800`, async ({ page }, testInfo) => {
        await comparisonService(page, { desktop: { desktop, titleBar: 'custom' }, theme });
        await open(page);
        await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');

        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

        expect(overflow).toBe(0);

        const below = await page.evaluate(() => {
          const workspace = document.querySelector('cx-comparison-view cx-workspace')!;

          return workspace.scrollHeight - workspace.clientHeight;
        });

        expect(below).toBe(0);
        await picture(page, testInfo, `comparison-${desktop}-${theme}`);
      });
    }
  }
});
