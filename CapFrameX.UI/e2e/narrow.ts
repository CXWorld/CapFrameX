import { Locator, Page, expect } from '@playwright/test';

/**
 * The smallest window the full layout is laid out for (UI plan 6.2).
 *
 * 1024 x 640 is what a 1366 x 768 display leaves at 125 % scaling, less the task bar. The views are
 * drawn for 1280 x 800; below that their cards go under each other and the workspace scrolls, and
 * nothing may lie over something else or be cut off without a way to reach it. What a view checks
 * at this size is in its own spec, which has its stubs; what the checks have in common is here.
 */
export const NARROW = { width: 1024, height: 640 };

/** Neither the page nor the workspace scrolls sideways. */
export async function expectNoSidewaysScroll(page: Page): Promise<void> {
  const overflow = await page.evaluate(() => {
    const workspace = document.querySelector('cx-workspace');

    return {
      page: document.documentElement.scrollWidth - document.documentElement.clientWidth,
      workspace: workspace ? workspace.scrollWidth - workspace.clientWidth : 0,
    };
  });

  expect(overflow, 'pixels that scroll sideways').toEqual({ page: 0, workspace: 0 });
}

/** Every tab of a tab list can be clicked: nothing lies over its middle. */
export async function expectTabsReachable(page: Page, label: string): Promise<void> {
  const covered = await page.getByRole('tablist', { name: label }).evaluate((list) =>
    Array.from(list.querySelectorAll<HTMLElement>('[role="tab"]'))
      .filter((tab) => {
        const box = tab.getBoundingClientRect();
        const top = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2);

        return !(top && tab.contains(top));
      })
      .map((tab) => tab.textContent?.trim() ?? ''),
  );

  expect(covered, `tabs of "${label}" that something lies over`).toEqual([]);
}

/** Every one of these shows its whole text or value: nothing of it is cut off by its own box. */
export async function expectWhole(locator: Locator): Promise<void> {
  await expect(locator.first()).toBeVisible();

  const cut = await locator.evaluateAll((elements) =>
    elements
      .filter((element) => element.scrollWidth > element.clientWidth + 1)
      .map((element) => (element instanceof HTMLInputElement ? `${element.getAttribute('aria-label')}: ${element.value}` : (element.textContent?.trim() ?? ''))),
  );

  expect(cut, 'texts that are cut off').toEqual([]);
}

/** One stands wholly above the other: they neither overlap nor stand side by side. */
export async function expectAbove(upper: Locator, lower: Locator): Promise<void> {
  const first = (await upper.boundingBox())!;
  const second = (await lower.boundingBox())!;

  expect(second.y, 'where the lower one starts').toBeGreaterThanOrEqual(first.y + first.height);
}
