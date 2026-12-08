import { ListRange } from '@angular/cdk/collections';
import { CdkVirtualScrollViewport } from '@angular/cdk/scrolling';

import { RowHeightScrollStrategy } from './row-heights';

/** The part of the viewport the strategy talks to, with a scroll position the test sets. */
class FakeViewport {
  scrolled = 0;
  size = 200;
  length = 0;
  total = 0;
  range: ListRange = { start: 0, end: 0 };
  offset = 0;

  getDataLength(): number {
    return this.length;
  }

  getViewportSize(): number {
    return this.size;
  }

  measureScrollOffset(): number {
    return this.scrolled;
  }

  getRenderedRange(): ListRange {
    return this.range;
  }

  setRenderedRange(range: ListRange): void {
    this.range = range;
  }

  setRenderedContentOffset(offset: number): void {
    this.offset = offset;
  }

  setTotalContentSize(size: number): void {
    this.total = size;
  }

  scrollToOffset(offset: number): void {
    this.scrolled = offset;
  }
}

describe('RowHeightScrollStrategy', () => {
  // A section label of 30 and cards of 50, repeated: the shape of the record list.
  const heights = Array.from({ length: 1000 }, (_, row) => (row % 10 === 0 ? 30 : 50));

  function attached(minBuffer = 100, maxBuffer = 200) {
    const strategy = new RowHeightScrollStrategy(50, minBuffer, maxBuffer);
    const viewport = new FakeViewport();

    viewport.length = heights.length;
    strategy.setHeights(heights);
    strategy.attach(viewport as unknown as CdkVirtualScrollViewport);

    return { strategy, viewport };
  }

  it('makes the list as tall as its rows together', () => {
    const { viewport } = attached();

    // A hundred labels of 30 and nine hundred cards of 50.
    expect(viewport.total).toBe(100 * 30 + 900 * 50);
  });

  it('finds the row under any position, including the edges of a row', () => {
    const { strategy } = attached();

    expect(strategy.rowAt(0, heights.length)).toBe(0);
    expect(strategy.rowAt(29, heights.length)).toBe(0);
    expect(strategy.rowAt(30, heights.length)).toBe(1);
    expect(strategy.rowAt(79, heights.length)).toBe(1);
    expect(strategy.rowAt(80, heights.length)).toBe(2);

    // Every row begins where the rows before it end.
    for (const row of [0, 1, 9, 10, 11, 500, 999]) {
      expect(strategy.rowAt(strategy.offsetOf(row), heights.length)).toBe(row);
    }
  });

  it('draws what is in view and a margin around it, and places it where it belongs', () => {
    const { strategy, viewport } = attached();

    viewport.scrolled = strategy.offsetOf(500);
    strategy.onContentScrolled();

    const { start, end } = viewport.range;

    expect(strategy.offsetOf(start)).toBeLessThanOrEqual(viewport.scrolled - 100);
    expect(strategy.offsetOf(end)).toBeGreaterThanOrEqual(viewport.scrolled + viewport.size + 100);
    expect(viewport.offset).toBe(strategy.offsetOf(start));
  });

  it('does not draw again while what is drawn still covers the view', () => {
    const { strategy, viewport } = attached();

    viewport.scrolled = strategy.offsetOf(500);
    strategy.onContentScrolled();

    const drawn = viewport.range;

    viewport.scrolled += 20;
    strategy.onContentScrolled();

    // The same object: nothing was set, so nothing is rendered again for a scroll of 20 pixels.
    expect(viewport.range).toBe(drawn);
  });

  it('follows a jump to the end', () => {
    const { strategy, viewport } = attached();

    viewport.scrolled = viewport.total - viewport.size;
    strategy.onContentScrolled();

    expect(viewport.range.end).toBe(heights.length);
  });

  it('grows with the data, and counts rows it has no height for yet at the fallback height', () => {
    const { strategy, viewport } = attached();

    viewport.length = heights.length + 4;
    strategy.onDataLengthChanged();

    expect(viewport.total).toBe(100 * 30 + 900 * 50 + 4 * 50);
    expect(strategy.rowAt(viewport.total - 1, viewport.length)).toBe(viewport.length - 1);
  });

  it('scrolls to where a row begins', () => {
    const { strategy, viewport } = attached();

    strategy.scrollToIndex(11, 'auto');

    expect(viewport.scrolled).toBe(30 + 9 * 50 + 30);
  });
});
