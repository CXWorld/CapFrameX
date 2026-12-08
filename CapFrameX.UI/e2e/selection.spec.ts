import { Page, expect, test } from '@playwright/test';

import { comparisonService } from './comparison-fixture';

/**
 * The choice of several records is each view's own.
 *
 * Comparison, Aggregation and Report all choose from the same list, and until they were merged
 * they shared one choice: emptying the runs to aggregate emptied the comparison put together a
 * view earlier. Each has a scope now (`RecordLibraryStore.selection`), and this is the walk between
 * the views that shows it. What a view does with its choice is its own spec's business.
 */

/** The heading's count: the chosen records while something is chosen, else the captures there are. */
function chosen(page: Page) {
  return page.locator('cx-record-library h2 .count');
}

function card(page: Page, id: string) {
  return page.locator(`cx-record-card[data-record-id="${id}"]`);
}

async function goTo(page: Page, name: string): Promise<void> {
  await page.locator('cx-rail').getByRole('link', { name }).click();
  await expect(card(page, 'cmp-1')).toBeVisible();
}

test.describe('the choice of several records', () => {
  test('what Comparison chose is not chosen in Aggregation or Report, and is still there on the way back', async ({ page }) => {
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/comparison');
    await expect(card(page, 'cmp-1')).toBeVisible();

    await card(page, 'cmp-1').click();
    await card(page, 'cmp-3').click({ modifiers: ['Control'] });
    await expect(chosen(page)).toHaveText('2 selected');

    for (const view of ['Aggregate', 'Report']) {
      await goTo(page, view);

      await expect(chosen(page)).not.toContainText('selected');
      await expect(card(page, 'cmp-1')).toHaveAttribute('aria-selected', 'false');
      await expect(card(page, 'cmp-3')).toHaveAttribute('aria-selected', 'false');
    }

    await goTo(page, 'Compare');

    await expect(chosen(page)).toHaveText('2 selected');
    await expect(card(page, 'cmp-1')).toHaveAttribute('aria-selected', 'true');
    await expect(card(page, 'cmp-3')).toHaveAttribute('aria-selected', 'true');
    await expect(card(page, 'cmp-2')).toHaveAttribute('aria-selected', 'false');
  });
});
