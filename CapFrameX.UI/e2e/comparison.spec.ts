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

  await expect(rows(page)).toHaveCount(ids.length);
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

    // Doom has no comment: it is named by when it was taken rather than by nothing.
    await expect(rows(page).nth(0).locator('b')).toHaveText('8P + 16E');
    await expect(rows(page).nth(1).locator('b')).toHaveText(/^\d+ \w{3} 2026, \d\d:\d\d$/);

    // Captures of two games: the game moves into the line under the label.
    await expect(rows(page).nth(1).locator('.meta')).toContainText('Doom: The Dark Ages');

    await page.getByRole('button', { name: /^Label: Comment/ }).click();
    await page.getByRole('menuitemradio', { name: 'GPU', exact: true }).first().click();
    await expect(rows(page).locator('b')).toHaveText(['Radeon RX 7900 XTX', 'GeForce RTX 5090']);

    await page.getByRole('button', { name: /^Label: GPU/ }).click();
    await page.getByRole('group').nth(1).getByRole('menuitemradio', { name: 'GPU driver' }).click();
    await expect(rows(page).locator('b')).toHaveText(['Radeon RX 7900 XTX · 25.11.1', 'GeForce RTX 5090 · 25.10.2']);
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
