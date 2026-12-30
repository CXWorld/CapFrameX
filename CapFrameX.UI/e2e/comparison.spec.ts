import { readFile } from 'node:fs/promises';

import { Download, Locator, Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { StoredSet, comparisonService } from './comparison-fixture';
import { LOOKS, NARROW, expectAbove, expectNoSidewaysScroll, expectTabsReachable, nameOf, stubOptionsOf } from './narrow';

/**
 * The comparison view, driven the way a user drives it, against `comparison-fixture.ts`.
 *
 * What is checked is the view's side: which records it compares and in which colours, what it asks
 * the service, what it shows of the answers, and what it saves. The statistics are the service's
 * and are tested there.
 */

const SIZE = { width: 1280, height: 800 };

/** The saved sets of the mockup's list. */
const MOCKUP_SETS: StoredSet[] = [
  ['set-1', '285K core configurations', ['cmp-1', 'cmp-2', 'cmp-3', 'cmp-4']],
  ['set-2', 'RTX 5090 vs RX 9070 XT', ['cmp-8', 'cmp-1', 'cmp-5', 'cmp-6', 'cmp-7', 'cmp-2']],
  ['set-3', 'Driver 32.0.101.9175', ['cmp-1', 'cmp-6']],
].map(([id, name, records]) => ({
  id: id as string,
  name: name as string,
  description: null,
  createdAt: '2026-11-20T10:00:00Z',
  updatedAt: '2026-11-20T10:00:00Z',
  revision: 1,
  options: { metrics: ['average', 'p1', 'p0dot2'], tab: 'bars' },
  items: (records as string[]).map((recordId) => ({ recordId, label: null, caption: null })),
}));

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

    // Both facts of a label are chosen in one opening: a click on an entry leaves the menu open,
    // with the rows behind it already renamed.
    const menu = page.getByRole('menu');

    await page.getByRole('button', { name: /^Label: Comment/ }).click();
    await menu.getByRole('menuitemradio', { name: 'GPU', exact: true }).first().click();
    await expect(rows(page).locator('b')).toHaveText(['GeForce RTX 5090', 'Radeon RX 7900 XTX']);
    await expect(menu).toBeVisible();
    await expect(menu.getByRole('menuitemradio', { name: 'GPU', exact: true }).first()).toHaveAttribute('aria-checked', 'true');
    await expect(menu.getByRole('menuitemradio', { name: 'Comment' }).first()).toHaveAttribute('aria-checked', 'false');

    await menu.getByRole('group').nth(1).getByRole('menuitemradio', { name: 'GPU driver' }).click();
    await expect(rows(page).locator('b')).toHaveText(['GeForce RTX 5090 · 25.10.2', 'Radeon RX 7900 XTX · 25.11.1']);
    await expect(menu).toBeVisible();

    // Escape closes it, and the keyboard is back on the button that opened it.
    await page.keyboard.press('Escape');
    await expect(menu).toHaveCount(0);
    await expect(page.getByRole('button', { name: /^Label: GPU, GPU driver/ })).toBeFocused();
  });

  for (const { others, names } of [
    { others: ['cmp-8'], names: ['Core Ultra 9 285K · Cyberpunk 2077', 'Core Ultra 9 285K · Doom: The Dark Ages'] },
    { others: ['cmp-2'], names: [/^Core Ultra 9 285K · 26 Oct 2026, \d\d:\d\d$/, /^Core Ultra 9 285K · 26 Oct 2026, \d\d:\d\d$/] },
    {
      others: ['cmp-2', 'cmp-8'],
      names: [
        /^Core Ultra 9 285K · Cyberpunk 2077 · 26 Oct 2026, \d\d:\d\d$/,
        /^Core Ultra 9 285K · Cyberpunk 2077 · 26 Oct 2026, \d\d:\d\d$/,
        'Core Ultra 9 285K · Doom: The Dark Ages',
      ],
    },
  ]) {
    test(`captures with the same label have a name of their own in the legend: ${others.join(', ')}`, async ({ page }, testInfo) => {
      await comparisonService(page, { desktop: { desktop: 'windows' } });
      await open(page);
      await choose(page, 'cmp-1', ...others);

      const legend = page.getByRole('list', { name: 'Legend' }).getByRole('listitem');
      await expect(legend.first()).toHaveText('8P + 16E');

      await page.getByRole('button', { name: /^Label: Comment/ }).click();
      await page.getByRole('menu').getByRole('menuitemradio', { name: 'CPU', exact: true }).first().click();
      await page.keyboard.press('Escape');

      // The rows say game and date below the label; a legend has nothing but the name, and neither has the baseline.
      await expect(rows(page).locator('b')).toHaveText(names.map(() => 'Core Ultra 9 285K'));
      await expect(legend).toHaveText(names);
      expect(new Set(await legend.allTextContents()).size).toBe(names.length);
      // What tells them apart stands at the end, where a name that is too long is cut off.
      expect(await legend.evaluateAll((entries) => entries.map((entry) => entry.scrollWidth - entry.clientWidth))).toEqual(names.map(() => 0));
      await picture(page, testInfo, `comparison-legend-${names.length}`);
      await expect(page.getByRole('button', { name: /^Baseline: Core Ultra 9 285K · / })).toBeVisible();
    });
  }

  test('the numbers and curves can be those of the display instead of the presents', async ({ page }, testInfo) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows' }, displayTimes: true });
    await page.setViewportSize(SIZE);
    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');
    await expect.poll(async () => (await lastDraw(page))?.series).toBe(2);

    const numbers = () => rows(page).first().locator('.bar, .value, span').allTextContents();
    const presented = await numbers();
    const points = (await lastDraw(page))!.points;

    await page.getByRole('button', { name: 'Source: presents' }).click();
    await expect(page.getByText('The average frame rate is always that of the presents.')).toBeVisible();
    await picture(page, testInfo, 'comparison-source-menu');
    await page.getByRole('menuitemradio', { name: 'Display changes' }).click();

    await expect(page.getByRole('button', { name: 'Source: display changes' })).toBeVisible();
    await expect(page.locator('cx-comparison-chart h4')).toHaveText('Display times');
    // Every other frame was never shown, and is no point of the curve.
    await expect.poll(async () => (await lastDraw(page))?.points).toBe(Math.floor(points / 2));
    await expect.poll(numbers).not.toEqual(presented);
    await picture(page, testInfo, 'comparison-display-changes');

    const asked = service.requests.filter((url) => url.searchParams.get('samples') === 'displaychange').map((url) => url.pathname);
    expect(asked).toEqual(expect.arrayContaining(['/api/records/cmp-1/analysis', '/api/records/cmp-2/analysis']));

    // It is a part of the comparison, and saved with it.
    await page.getByRole('button', { name: 'Save set' }).click();
    await page.getByRole('dialog').getByRole('textbox').fill('Shown');
    await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
    await expect.poll(() => service.sets[0]?.options['samples']).toBe('displaychange');
  });

  test('without display times in one of them, presents count for all captures, and the button says why', async ({ page }, testInfo) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows' }, displayTimes: true, withoutDisplayTimes: 'cmp-2' });
    await page.setViewportSize(SIZE);
    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');
    await page.getByRole('button', { name: 'Source: presents' }).click();
    await page.getByRole('menuitemradio', { name: 'Display changes' }).click();

    const button = page.getByRole('button', { name: 'Source: presents' });
    await expect(button).toHaveAttribute('title', '8P + 8E has no display times, so presents count for all.');
    await expect(page.locator('cx-comparison-chart h4')).toHaveText('Frame times');
    expect(service.requests.filter((url) => url.searchParams.has('samples'))).toEqual([]);
    await button.click();
    await picture(page, testInfo, 'comparison-source-missing');
    await page.keyboard.press('Escape');

    // Without that capture the choice is in effect.
    await card(page, 'cmp-2').click({ modifiers: ['Control'] });
    await expect(page.getByRole('button', { name: 'Source: display changes' })).toBeVisible();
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

    // The sort menu stays open under a click, so by what and which way are set in one opening.
    const sortMenu = page.getByRole('menu');
    const sortBy = async (entry: string) => sortMenu.getByRole('menuitemradio', { name: entry }).click();

    await page.getByRole('button', { name: /^Sort: / }).click();
    await sortBy('Lowest first');
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 8E', '8P + 16E']);
    await expect(sortMenu.getByRole('menuitemradio', { name: 'Lowest first' })).toHaveAttribute('aria-checked', 'true');

    // The order they were chosen in has no direction: the two entries for it leave the open menu.
    await sortBy('Order chosen');
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 16E', '8P + 8E']);
    await expect(sortMenu.getByRole('menuitemradio', { name: 'Lowest first' })).toHaveCount(0);

    // Labels sort as 1.x's alphanumeric comparer does: 8E before 16E.
    await sortBy('Comment');
    await sortBy('A to Z');
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 8E', '8P + 16E']);

    // A click beside the menu closes it.
    await page.locator('cx-page-header h1').click();
    await expect(sortMenu).toHaveCount(0);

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
    await expect
      .poll(() => service.requests.filter((url) => url.pathname.endsWith('/analysis')).at(-1)?.searchParams.get('metrics'))
      .toBe('average,p1');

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
    await page.keyboard.press('Escape');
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
    await picture(page, testInfo, 'comparison-distribution');

    // Back from another view through the rail, the comparison opens on the tab it was left on.
    await page.getByRole('link', { name: 'Analysis' }).click();
    await expect(page).toHaveURL(/\/analysis/); // a click before that is one within the comparison, which opens the bars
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

  test('the variances show how far the frame times jump, for every capture and inside the range', async ({ page }, testInfo) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });

    await open(page);
    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');
    await page.getByRole('tab', { name: 'Variances' }).click();
    await expect(page).toHaveURL(/\/comparison\?tab=variances$/);

    const table = page.getByRole('table', { name: 'Variances' });
    const lines = table.locator('tbody tr');
    const shares = (line: Locator) =>
      line.locator('td.num').evaluateAll((cells) => cells.map((cell) => Number(cell.textContent!.replace(' %', ''))));

    await expect(table.locator('thead th.num')).toHaveText(['< 2 ms', '2–4 ms', '4–8 ms', '8–12 ms', '> 12 ms']);
    await expect(lines.locator('.label')).toHaveText(['8P + 16E', '8P + 8E', '8P + 0E', '6P + 0E']);
    await expect(lines.first().locator('td.num').first()).toHaveText(/^\d+\.\d\d %$/);

    const whole = await shares(lines.first());

    expect(whole.reduce((sum, share) => sum + share, 0)).toBeCloseTo(100, 1);
    expect(whole[4]).toBeGreaterThan(0);

    // The bar is as long for every capture, and its steps are as wide as the numbers say; a share
    // of nothing has no step.
    for (const line of await lines.all()) {
      const numbers = (await shares(line)).filter((share) => share > 0);
      const bar = (await line.locator('.bar').boundingBox())!;
      const steps = await line.locator('.bar i').evaluateAll((all) => all.map((step) => step.getBoundingClientRect().width));

      expect(steps).toHaveLength(numbers.length);
      expect(steps[0] / bar.width).toBeCloseTo(numbers[0] / 100, 1);
      expect(steps.at(-1)).toBeGreaterThanOrEqual(2);
      expect(steps.reduce((sum, width) => sum + width, 0) + 2 * (steps.length - 1)).toBeCloseTo(bar.width, 0);
    }

    // The heading of a column has the colour of its step in the bar: it is the legend.
    const colors = (at: Locator) => at.evaluateAll((all) => all.map((mark) => getComputedStyle(mark).backgroundColor));

    expect(await colors(table.locator('thead .step'))).toHaveLength(5);
    expect(new Set(await colors(table.locator('thead .step'))).size).toBe(5);
    expect((await colors(lines.first().locator('.bar i')))[0]).toBe((await colors(table.locator('thead .step')))[0]);
    await picture(page, testInfo, 'comparison-variances');

    // No frames are read for it beyond the ones of the bars at the start.
    expect(service.requests.filter((url) => url.pathname.endsWith('/series'))).toHaveLength(4);

    // In the comparison's order, and with nothing to draw a picture of.
    await page.getByRole('button', { name: /^Sort: / }).click();
    await page.getByRole('menuitemradio', { name: 'Lowest first' }).click();
    await page.keyboard.press('Escape');
    await expect(lines.locator('.label')).toHaveText(['6P + 0E', '8P + 0E', '8P + 8E', '8P + 16E']);
    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await expect(page.getByRole('menuitem', { name: 'Chart as PNG' })).toBeDisabled();
    await page.keyboard.press('Escape');

    // Another range is another answer: before the first long frame nothing jumps by 12 ms.
    await page.getByRole('tab', { name: 'Frame times' }).click();
    await expect.poll(() => lastDraw(page).then((draw) => draw?.series)).toBe(4);

    const plot = (await page.locator('cx-comparison-chart .u-over').boundingBox())!;

    await page.mouse.move(plot.x + 1, plot.y + plot.height / 2);
    await page.mouse.down();
    await page.mouse.move(plot.x + plot.width * 0.05, plot.y + plot.height / 2, { steps: 5 });
    await page.mouse.up();
    await page.getByRole('button', { name: 'Set as range' }).click();
    await page.getByRole('tab', { name: 'Variances' }).click();
    await expect(lines.last().locator('td.num').last()).toHaveText('0.00 %');
    expect(await shares(lines.last())).not.toEqual(whole);
  });

  test('a capture the service has no variances of keeps its row, without a bar', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, withoutVariances: 'cmp-1' });
    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');
    await page.getByRole('tab', { name: 'Variances' }).click();

    const lines = page.locator('cx-comparison-variances tbody tr');

    // The first chosen has none; the headings come from the one that has.
    await expect(lines.nth(1).locator('.bar i').first()).toBeVisible();
    await expect(lines.nth(0).locator('.label')).toHaveText('8P + 16E');
    await expect(lines.nth(0).locator('td.num')).toHaveText(['—', '—', '—', '—', '—']);
    await expect(lines.nth(0).locator('.bar i')).toHaveCount(0);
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

  test('a comparison is saved as a set, saved again, closed, opened, renamed, copied and deleted', async ({ page }, testInfo) => {
    const service = await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });

    await open(page);

    const sets = page.locator('cx-saved-sets-list');
    const header = page.locator('cx-comparison-header');

    await expect(sets).toContainText('Nothing saved yet.');

    await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');
    await page.getByRole('group', { name: 'Metrics of the comparison' }).getByRole('button', { name: 'Remove 0.2% percentile' }).click();
    await page.getByRole('button', { name: 'More for 8P + 8E' }).click();
    await page.getByRole('menuitem', { name: 'Use as baseline' }).click();

    await page.getByRole('button', { name: 'Save set' }).click();

    const dialog = page.getByRole('dialog', { name: 'Save the comparison' });

    await expect(dialog.getByLabel('Name of the set')).toHaveValue('Cyberpunk 2077');
    await dialog.getByLabel('Name of the set').fill('285K core configurations');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog).toHaveCount(0);

    await expect(header.locator('h1')).toHaveText('285K core configurations');
    await expect(page).toHaveURL(/set=set-1/);
    await expect(sets.getByRole('button', { name: /^285K core configurations/ })).toHaveAttribute('aria-current', 'true');
    await expect(sets.locator('.count')).toHaveText('4');
    await expect(page.getByRole('button', { name: 'Save set' })).toBeDisabled();

    // What was saved: the records in the order chosen, and how they are shown.
    const stored = service.sets[0];

    expect(stored.items.map((item) => item.recordId)).toEqual(['cmp-1', 'cmp-2', 'cmp-3', 'cmp-4']);
    expect(stored.items[1].caption).toBe('Cyberpunk 2077 · 8P + 8E');
    expect(stored.options).toMatchObject({ metrics: ['average', 'p1'], baseline: 'cmp-2', labelFirst: 'comment', sort: 'metric-1' });

    // A change makes it modified; looking at another tab does not.
    await page.getByRole('tablist', { name: 'Comparison views' }).getByRole('tab', { name: 'L-shape' }).click();
    await expect(header).not.toContainText('modified');
    await page.getByRole('tablist', { name: 'Comparison views' }).getByRole('tab', { name: 'Bars' }).click();
    await page.getByRole('button', { name: /^Sort: / }).click();
    await page.getByRole('menuitemradio', { name: 'Lowest first' }).click();
    await page.keyboard.press('Escape');
    await expect(header).toContainText('modified');
    await picture(page, testInfo, 'comparison-saved-modified');

    await page.getByRole('button', { name: 'Save set' }).click();
    await expect(header).not.toContainText('modified');

    const update = service.requests.filter((url) => url.pathname === '/api/comparisons/set-1').at(-1);

    expect(update).toBeTruthy();
    expect(service.sets[0].revision).toBe(2);
    expect(service.sets[0].options).toMatchObject({ descending: false });

    // An empty comparison is no set.
    await page.getByRole('button', { name: 'Clear the selection' }).click();
    await expect(header.locator('h1')).toHaveText('Comparison');
    await expect(page).not.toHaveURL(/set=/);

    // Opening it chooses its records in its order and arranges the view as it was saved.
    await sets.getByRole('button', { name: /^285K core configurations/ }).click();
    await expect(page.locator('cx-record-library h2 .count')).toHaveText('4 selected');
    await expect(header.locator('h1')).toHaveText('285K core configurations');
    await expect(rows(page).nth(0).locator('.bar')).toHaveCount(2);
    await expect(page.getByRole('button', { name: /^Baseline: 8P \+ 8E/ })).toBeVisible();
    await expect(rows(page).locator('b')).toHaveText(['6P + 0E', '8P + 0E', '8P + 8E', '8P + 16E']);
    await expect(header).not.toContainText('modified');

    await page.getByRole('button', { name: 'More for the set 285K core configurations' }).click();
    await page.getByRole('menuitem', { name: 'Rename…' }).click();
    await page.getByRole('dialog', { name: 'Rename the set' }).getByLabel('Name of the set').fill('Core configurations');
    await page.getByRole('dialog', { name: 'Rename the set' }).getByRole('button', { name: 'Rename' }).click();
    await expect(header.locator('h1')).toHaveText('Core configurations');
    await expect(sets).toContainText('Core configurations');

    await page.getByRole('button', { name: 'More for the set Core configurations' }).click();
    await page.getByRole('menuitem', { name: 'Duplicate…' }).click();
    await page.getByRole('dialog', { name: 'Duplicate the set' }).getByRole('button', { name: 'Duplicate' }).click();
    await expect(sets.locator('li')).toHaveCount(2);
    await expect(sets).toContainText('Core configurations (copy)');
    await picture(page, testInfo, 'comparison-saved-sets');

    await page.getByRole('button', { name: 'More for the set Core configurations', exact: true }).click();
    await page.getByRole('menuitem', { name: 'Delete…' }).click();
    await page.getByRole('alertdialog', { name: 'Delete this set?' }).getByRole('button', { name: 'Delete' }).click();
    await expect(sets.locator('li')).toHaveCount(1);
    await expect(header.locator('h1')).toHaveText('Comparison');
    await expect(page).not.toHaveURL(/set=/);
    // Its captures stay chosen: deleting a set deletes no capture.
    await expect(page.locator('cx-record-library h2 .count')).toHaveText('4 selected');
  });

  test('a link opens a set on its tab, and a capture it lost is named and taken out', async ({ page }, testInfo) => {
    const set: StoredSet = {
      id: 'set-7',
      name: 'Driver 25.11.1',
      description: null,
      createdAt: '2026-12-01T10:00:00Z',
      updatedAt: '2026-12-01T10:00:00Z',
      revision: 3,
      options: { metrics: ['average', 'p1'], tab: 'lshape', labelFirst: 'comment', labelSecond: 'none' },
      items: [
        { recordId: 'cmp-2', label: null, caption: 'Cyberpunk 2077 · 8P + 8E' },
        { recordId: 'cmp-3', label: 'Without E-cores', caption: 'Cyberpunk 2077 · Without E-cores' },
        { recordId: 'cmp-1', label: 'All cores', caption: 'Cyberpunk 2077 · All cores' },
      ],
    };
    const service = await comparisonService(page, { desktop: { desktop: 'windows', titleBar: 'custom' }, sets: [set] });

    service.gone.add('cmp-3');

    await page.setViewportSize(SIZE);
    await page.goto('/comparison?set=set-7');

    await expect(page.locator('cx-comparison-header h1')).toHaveText('Driver 25.11.1');
    await expect(page).toHaveURL(/tab=lshape/);
    await expect(page.locator('cx-record-library h2 .count')).toHaveText('2 selected');
    await expect(page.locator('cx-saved-sets-list')).toContainText('1 gone');

    const missing = page.getByRole('status').filter({ hasText: 'no longer in the library' });

    await expect(missing).toContainText('One capture of this set is no longer in the library: Without E-cores.');
    await picture(page, testInfo, 'comparison-missing');

    // The order of the set, and the names it gave.
    await page.getByRole('tablist', { name: 'Comparison views' }).getByRole('tab', { name: 'Bars' }).click();
    await page.getByRole('button', { name: /^Sort: / }).click();
    await page.getByRole('menuitemradio', { name: 'Order chosen' }).click();
    await page.keyboard.press('Escape');
    await expect(rows(page).locator('b')).toHaveText(['8P + 8E', 'All cores']);

    await missing.getByRole('button', { name: 'Take it out of the set' }).click();
    await expect(missing).toHaveCount(0);
    expect(service.sets[0].items.map((item) => item.recordId)).toEqual(['cmp-2', 'cmp-1']);
    expect(service.sets[0].revision).toBe(4);
  });

  test('a name that is taken is refused where it was typed, and a set saved meanwhile is not written over', async ({ page }) => {
    const service = await comparisonService(page, {
      desktop: { desktop: 'windows', titleBar: 'custom' },
      sets: [
        {
          id: 'set-1',
          name: 'Taken',
          description: null,
          createdAt: '2026-12-01T10:00:00Z',
          updatedAt: '2026-12-01T10:00:00Z',
          revision: 1,
          options: {},
          items: [{ recordId: 'cmp-1', label: null, caption: null }],
        },
      ],
    });

    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');
    await page.getByRole('button', { name: 'Save as' }).click();

    const dialog = page.getByRole('dialog', { name: 'Save the comparison' });

    await dialog.getByLabel('Name of the set').fill('taken');
    await dialog.getByRole('button', { name: 'Save' }).click();
    await expect(dialog.getByRole('alert')).toContainText('"taken" is taken');
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    expect(service.sets).toHaveLength(1);

    // Opened here, saved from another window meanwhile, changed here: the save is refused.
    await page.locator('cx-saved-sets-list').getByRole('button', { name: /^Taken/ }).click();
    await expect(page.locator('cx-comparison-header h1')).toHaveText('Taken');
    service.sets[0].revision = 5;
    await choose(page, 'cmp-1', 'cmp-4');
    await page.getByRole('button', { name: 'Save set' }).click();
    await expect(page.getByText('The set changed meanwhile.')).toBeVisible();
    expect(service.sets[0].items.map((item) => item.recordId)).toEqual(['cmp-1']);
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

test.describe('comparison, the set from before a restart', () => {
  /**
   * Answers the settings with a set the service remembers as open last, and keeps what the view
   * tells the service about it. Call after `comparisonService`.
   */
  async function remembering(page: Page, lastSetId: string | null): Promise<{ notes: unknown[] }> {
    const kept = { notes: [] as unknown[] };
    const settings = {
      analysis: {
        stutteringFactor: 2.5,
        stutteringThreshold: 25,
        movingAverageWindowSize: 500,
        intervalAverageWindowTime: 500,
        fpsValuesRoundingDigits: 1,
        outlierMethod: 'None',
        metrics: ['average', 'p95', 'onePercentLowAverage', 'zerodotOnePercentLowAverage'],
        lShapeMetric: 'Frametimes',
      },
      paths: { captureDirectory: 'Documents/CapFrameX/Captures' },
      appearance: { theme: 'dark', adaptToDesktop: true },
      import: { offered: true },
      // What the service held when the application started; a note does not change this answer,
      // so a test sees what the view does of its own accord.
      comparison: { lastSetId },
    };

    await page.route('**/api/settings', (route) => {
      if (route.request().method() === 'PATCH') {
        kept.notes.push((route.request().postDataJSON() as { comparison?: unknown }).comparison);
      }

      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(settings) });
    });

    return kept;
  }

  test('the set that was open last opens again, as it was saved', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, sets: MOCKUP_SETS });
    const service = await remembering(page, 'set-2');

    await page.setViewportSize(SIZE);
    await page.goto('/comparison');

    await expect(page.locator('cx-comparison-header h1')).toHaveText('RTX 5090 vs RX 9070 XT');
    await expect(page.locator('cx-record-library h2 .count')).toHaveText('6 selected');
    await expect(page).toHaveURL(/set=set-2/);
    await expect(page.locator('cx-comparison-header')).not.toContainText('modified');

    // The service already knows which set is open: it is told nothing.
    expect(service.notes).toEqual([]);
  });

  test('opening a set tells the service, and so does letting go of it', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, sets: MOCKUP_SETS });
    const service = await remembering(page, null);

    await open(page);
    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();

    await page.locator('cx-saved-sets-list').getByRole('button', { name: /^285K core configurations/ }).click();
    await expect(page.locator('cx-comparison-header h1')).toHaveText('285K core configurations');
    await expect.poll(() => service.notes).toEqual([{ lastSetId: 'set-1' }]);

    // Another set is another note; the same one again is none.
    await page.locator('cx-saved-sets-list').getByRole('button', { name: /^Driver 32/ }).click();
    await expect(page.locator('cx-comparison-header h1')).toHaveText('Driver 32.0.101.9175');
    await expect.poll(() => service.notes).toEqual([{ lastSetId: 'set-1' }, { lastSetId: 'set-3' }]);

    // An empty comparison is no set, and none is what the next start opens with.
    await page.getByRole('button', { name: 'Clear the selection' }).click();
    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();
    await expect.poll(() => service.notes.at(-1)).toEqual({ forgetLastSet: true });
    expect(service.notes).toHaveLength(3);
  });

  test('a remembered set that is gone is forgotten without a word', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, sets: MOCKUP_SETS });
    const service = await remembering(page, 'set-deleted-elsewhere');

    await open(page);

    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();
    await expect.poll(() => service.notes).toEqual([{ forgetLastSet: true }]);
    await expect(page).not.toHaveURL(/set=/);

    // Nobody asked for that set by hand, so nobody is told it could not be opened.
    await expect(page.locator('cx-status-bar .error')).toHaveCount(0);
  });

  test('it opens once: a set let go of stays closed when the view is entered again', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, sets: MOCKUP_SETS });
    await remembering(page, 'set-1');

    await page.setViewportSize(SIZE);
    await page.goto('/comparison');
    await expect(page.locator('cx-comparison-header h1')).toHaveText('285K core configurations');

    await page.getByRole('button', { name: 'Clear the selection' }).click();
    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();

    await page.locator('cx-rail').getByRole('link', { name: 'Analysis' }).click();
    await expect(page).toHaveURL(/\/analysis/);
    await page.locator('cx-rail').getByRole('link', { name: 'Compare' }).click();

    await expect(page.getByText('Nothing to compare yet.')).toBeVisible();
    await expect(page).not.toHaveURL(/set=/);
  });

  test('an address that names a set wins over the one remembered', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, sets: MOCKUP_SETS });
    const service = await remembering(page, 'set-1');

    await page.setViewportSize(SIZE);
    await page.goto('/comparison?set=set-3');

    await expect(page.locator('cx-comparison-header h1')).toHaveText('Driver 32.0.101.9175');
    await expect.poll(() => service.notes).toEqual([{ lastSetId: 'set-3' }]);
  });
});

test.describe('comparison export', () => {
  /** Chooses an entry of the Export menu and waits for the file it hands to the browser. */
  async function exportFile(page: Page, entry: string): Promise<{ download: Download; content: Buffer }> {
    await page.getByRole('button', { name: 'Export', exact: true }).click();

    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: entry }).click()]);

    return { download, content: await readFile((await download.path())!) };
  }

  test('nothing to export while nothing is compared', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);

    await expect(page.getByRole('button', { name: 'Export', exact: true })).toBeDisabled();
  });

  test('the table is saved as CSV: every capture in the order on screen, with its differences to the baseline', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);
    await choose(page, 'cmp-4', 'cmp-1', 'cmp-2');
    await expect(rows(page).locator('b')).toHaveText(['8P + 16E', '8P + 8E', '6P + 0E']);

    // What the table of its own shows is what the file holds.
    await page.getByRole('tab', { name: 'Table' }).click();

    const shown = await page.locator('cx-comparison-table tbody tr').evaluateAll((lines) =>
      lines.map((line) => ({
        label: line.querySelector('.label')!.textContent!.trim(),
        // The value of the first metric, without the difference under it.
        average: line.querySelector('td')!.childNodes[0].textContent!.trim(),
        delta: line.querySelector('td .delta')?.textContent?.trim() ?? '',
      })),
    );

    const { download, content } = await exportFile(page, 'Table as CSV');
    const lines = content.toString('utf8').trimEnd().split('\r\n');

    expect(download.suggestedFilename()).toMatch(/^comparison_Cyberpunk-2077_\d{4}-\d\d-\d\d_\d{4}\.csv$/);
    expect(lines[0]).toBe(
      'Capture,Game,Captured,Baseline,Source,Avg (fps),P1 (fps),P0.2 (fps),Avg vs. baseline (%),P1 vs. baseline (%),P0.2 vs. baseline (%),Stutter (%),Frames,' +
        'Variance < 2 ms (%),Variance 2-4 ms (%),Variance 4-8 ms (%),Variance 8-12 ms (%),Variance > 12 ms (%)',
    );
    expect(lines).toHaveLength(4);

    const cells = lines.slice(1).map((line) => line.split(','));

    expect(cells.map((line) => line[0])).toEqual(['8P + 16E', '8P + 8E', '6P + 0E']);
    expect(cells.map((line) => line[1])).toEqual(['Cyberpunk 2077', 'Cyberpunk 2077', 'Cyberpunk 2077']);
    expect(cells.map((line) => line[3])).toEqual(['', '', 'yes']);
    expect(cells.map((line) => line[5])).toEqual(shown.map((row) => row.average));

    // "+35.8 %" in the table is 35.8 in the file; the baseline has none in either.
    expect(cells.map((line) => line[8])).toEqual(shown.map((row) => row.delta.replace(/[+ %]/g, '').replace('−', '-').replace('±', '')));
    expect(cells[2][8]).toBe('');
    expect(Number(cells[0][12])).toBeGreaterThan(1000);
    expect(cells[0].slice(13).reduce((sum, cell) => sum + Number(cell), 0)).toBeCloseTo(100, 1);

    await expect(page.locator('cx-comparison-export .status')).toContainText('Saved comparison_Cyberpunk-2077');
  });

  test('the chart on screen is saved as a picture with its legend, named after the set and the chart', async ({ page }, testInfo) => {
    await comparisonService(page, { desktop: { desktop: 'windows' }, sets: MOCKUP_SETS });
    await page.setViewportSize(SIZE);
    await page.goto('/comparison?set=set-1&tab=frametimes');
    await expect(page.locator('cx-record-library h2 .count')).toHaveText('4 selected');
    await expect.poll(async () => (await lastDraw(page))?.series).toBe(4);

    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await expect(page.getByRole('menuitem')).toHaveText(['Chart as PNG', 'Table as CSV', 'Copy table', 'Share with its captures…']);
    await picture(page, testInfo, 'comparison-export-menu');
    await page.keyboard.press('Escape');

    // The chart's own canvas; the overview under it has one too.
    const canvas = await page.locator('cx-comparison-chart cx-multi-chart canvas').evaluate((element: HTMLCanvasElement) => ({
      width: element.width,
      height: element.height,
    }));
    const { download, content } = await exportFile(page, 'Chart as PNG');

    expect(download.suggestedFilename()).toMatch(/^comparison_285K-core-configurations_Frame-times_\d{4}-\d\d-\d\d_\d{4}\.png$/);
    expect(content.subarray(1, 4).toString('ascii')).toBe('PNG');

    // As wide as the chart, and taller by the title and the legend above it.
    expect(content.readUInt32BE(16)).toBe(canvas.width);
    expect(content.readUInt32BE(20)).toBeGreaterThan(canvas.height + 30);

    // Kept with the run, to be looked at: what is drawn above the chart is not something to assert.
    const kept = testInfo.outputPath('comparison-chart.png');

    await download.saveAs(kept);
    await testInfo.attach('comparison-chart', { path: kept, contentType: 'image/png' });

    // The frame rate over time is another chart, and another name.
    await page.getByRole('radio', { name: 'FPS' }).click();
    expect((await exportFile(page, 'Chart as PNG')).download.suggestedFilename()).toContain('_Frame-rate_');
  });

  test('the table of its own has no chart to save, and says so', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');
    await page.getByRole('tab', { name: 'Table' }).click();

    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await expect(page.getByRole('menuitem', { name: 'Chart as PNG' })).toBeDisabled();
    await expect(page.getByRole('menuitem', { name: 'Table as CSV' })).toBeEnabled();
  });

  test('the table goes to the clipboard, tab-separated', async ({ page, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await open(page);
    await choose(page, 'cmp-1', 'cmp-2');

    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await page.getByRole('menuitem', { name: 'Copy table' }).click();
    await expect(page.locator('cx-comparison-export .status')).toHaveText('Copied 2 captures');

    // Windows hands the clipboard's text back with its own line ends.
    const text = (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, '\n');
    const lines = text.trimEnd().split('\n');

    expect(lines).toHaveLength(3);
    expect(lines[0].split('\t').slice(0, 6)).toEqual(['Capture', 'Game', 'Captured', 'Baseline', 'Source', 'Avg (fps)']);
    expect(lines[1].split('\t')[0]).toBe('8P + 16E');
    expect(lines[1].split('\t')[3]).toBe('yes');
  });
});

test.describe('comparison, a narrow window', () => {
  for (const look of LOOKS) {
    test(`${nameOf(look)}: the tools go under the tabs instead of over them, and the table under the chart`, async ({ page }, testInfo) => {
      await comparisonService(page, stubOptionsOf(look));
      await open(page);
      await choose(page, 'cmp-1', 'cmp-2', 'cmp-3', 'cmp-4');

      // At 1280 the tools sit at the end of the tab row, level with the tabs.
      const row = page.locator('cx-tab-row');

      await expect(row).not.toHaveClass(/stacked/);
      await expectTabsReachable(page, 'Comparison views');

      await page.setViewportSize(NARROW);
      await expect(row).toHaveClass(/stacked/);
      await expectTabsReachable(page, 'Comparison views');
      await expectAbove(page.getByRole('tablist', { name: 'Comparison views' }), page.locator('cx-order-tools'));
      await expectAbove(page.locator('cx-comparison-chart'), page.locator('cx-comparison-table'));
      await expectNoSidewaysScroll(page);
      await picture(page, testInfo, `comparison-narrow-${look.desktop}-${look.theme}`);

      // The tab that lay under the tools opens with a click.
      await page.getByRole('tab', { name: 'Table' }).click();
      await expect(page).toHaveURL(/tab=table/);
      await expectTabsReachable(page, 'Comparison views');

      // Bars and numbers of the variances share the width that is left, with nothing cut off.
      await page.getByRole('tab', { name: 'Variances' }).click();
      await expect(page.locator('cx-comparison-variances td.num').first()).toBeVisible();

      const cut = await page.locator('cx-comparison-variances .scroll').evaluate((box) => box.scrollWidth - box.clientWidth);

      expect(cut).toBe(0);
      expect((await page.locator('cx-comparison-variances .bar').first().boundingBox())!.width).toBeGreaterThan(80);
      await expectNoSidewaysScroll(page);
      await picture(page, testInfo, `comparison-narrow-variances-${look.desktop}-${look.theme}`);

      // A tab without tools has nothing to stack.
      await page.getByRole('tab', { name: 'L-shape' }).click();
      await expect(row).not.toHaveClass(/stacked/);
    });
  }
});

test.describe('comparison looks', () => {
  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`${desktop}, ${theme}: nothing is cut off at 1280 x 800`, async ({ page }, testInfo) => {
        // As the mockup draws it: three saved sets, the first of them open, with its four captures.
        await comparisonService(page, { desktop: { desktop, titleBar: 'custom' }, theme, sets: MOCKUP_SETS });
        await page.setViewportSize(SIZE);
        await page.goto('/comparison?set=set-1');
        await expect(page.locator('cx-record-library h2 .count')).toHaveText('4 selected');
        await expect(page.locator('cx-comparison-table tbody tr')).toHaveCount(4);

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
