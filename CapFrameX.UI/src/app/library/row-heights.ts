import {
  CdkVirtualScrollViewport,
  VIRTUAL_SCROLL_STRATEGY,
  VirtualScrollStrategy,
} from '@angular/cdk/scrolling';
import { Directive, OnChanges, forwardRef, input } from '@angular/core';
import { Observable, Subject, distinctUntilChanged } from 'rxjs';

/**
 * Virtual scrolling over rows whose heights are known before they are drawn, but not all equal.
 *
 * The CDK's own strategy takes one item size, and the record list has two kinds of row: a section
 * label and a card. Measuring rows as they render (the CDK's experimental autosize strategy) would
 * make the scrollbar jump while the user drags it; here every row's height is given, so where any
 * row sits is a sum, known at once for the whole list.
 *
 * The offsets are prefix sums: `offsets[i]` is where row `i` begins, `offsets[n]` is the height of
 * the whole list. Finding the row at a scroll position is a binary search over them, so a list of
 * five thousand rows costs no more per scroll event than one of fifty.
 */
export class RowHeightScrollStrategy implements VirtualScrollStrategy {
  private readonly index = new Subject<number>();
  private viewport: CdkVirtualScrollViewport | null = null;
  private heights: readonly number[] = [];
  private offsets: number[] = [0];

  /** The first row in view, as the viewport reports it to whoever listens. */
  readonly scrolledIndexChange: Observable<number> = this.index.pipe(distinctUntilChanged());

  /**
   * @param fallbackHeight The height of a row the heights do not name yet. The data and the heights
   *   reach the viewport through two inputs, so for a moment one may be longer than the other.
   * @param minBufferPx How much has to stay rendered beyond either edge before more is drawn.
   * @param maxBufferPx How much is rendered beyond either edge once more is drawn: the margin that
   *   keeps a slow scroll from re-rendering on every event.
   */
  constructor(
    private readonly fallbackHeight: number,
    private readonly minBufferPx = 240,
    private readonly maxBufferPx = 480,
  ) {}

  /** Takes the height of every row, in order. */
  setHeights(heights: readonly number[]): void {
    if (heights === this.heights) {
      return;
    }

    this.heights = heights;
    this.offsets = new Array<number>(heights.length + 1);
    this.offsets[0] = 0;

    for (let row = 0; row < heights.length; row++) {
      this.offsets[row + 1] = this.offsets[row] + heights[row];
    }

    this.updateTotalSize();
    this.updateRenderedRange();
  }

  /** Where a row begins, in pixels from the top of the list. */
  offsetOf(row: number): number {
    if (row <= 0) {
      return 0;
    }

    const known = this.heights.length;

    return row <= known ? this.offsets[row] : this.offsets[known] + (row - known) * this.fallbackHeight;
  }

  /** The row under a position, in pixels from the top of the list. */
  rowAt(offset: number, rows: number): number {
    if (rows <= 0 || offset <= 0) {
      return 0;
    }

    const known = Math.min(rows, this.heights.length);

    if (offset >= this.offsets[known]) {
      // Beyond the rows whose heights are known: what is left is of the fallback height.
      const beyond = Math.floor((offset - this.offsets[known]) / this.fallbackHeight);

      return Math.min(rows - 1, known + beyond);
    }

    // The last row that begins at or before the offset.
    let low = 0;
    let high = known - 1;

    while (low < high) {
      const middle = (low + high + 1) >> 1;

      if (this.offsets[middle] <= offset) {
        low = middle;
      } else {
        high = middle - 1;
      }
    }

    return low;
  }

  attach(viewport: CdkVirtualScrollViewport): void {
    this.viewport = viewport;
    this.updateTotalSize();
    this.updateRenderedRange();
  }

  detach(): void {
    this.index.complete();
    this.viewport = null;
  }

  onContentScrolled(): void {
    this.updateRenderedRange();
  }

  onDataLengthChanged(): void {
    this.updateTotalSize();
    this.updateRenderedRange();
  }

  onContentRendered(): void {
    // Nothing is measured: every height was given.
  }

  onRenderedOffsetChanged(): void {
    // The offset is always the one this strategy set.
  }

  scrollToIndex(index: number, behavior: ScrollBehavior): void {
    this.viewport?.scrollToOffset(this.offsetOf(index), behavior);
  }

  private updateTotalSize(): void {
    if (this.viewport) {
      this.viewport.setTotalContentSize(this.offsetOf(this.viewport.getDataLength()));
    }
  }

  private updateRenderedRange(): void {
    const viewport = this.viewport;

    if (!viewport) {
      return;
    }

    const rows = viewport.getDataLength();
    const size = viewport.getViewportSize();
    const scrolled = viewport.measureScrollOffset();
    const total = this.offsetOf(rows);
    const current = viewport.getRenderedRange();

    // What has to be on screen, with the smaller margin on either side.
    const needStart = Math.max(0, scrolled - this.minBufferPx);
    const needEnd = Math.min(total, scrolled + size + this.minBufferPx);

    const covered =
      current.end <= rows &&
      current.end > current.start &&
      this.offsetOf(current.start) <= needStart &&
      this.offsetOf(current.end) >= needEnd;

    if (!covered) {
      // Draw more than is needed, so the next few scroll events find it already there.
      const start = this.rowAt(Math.max(0, scrolled - this.maxBufferPx), rows);
      const end = Math.min(rows, this.rowAt(scrolled + size + this.maxBufferPx, rows) + 1);

      viewport.setRenderedRange({ start, end });
      viewport.setRenderedContentOffset(this.offsetOf(start));
    }

    this.index.next(this.rowAt(scrolled, rows));
  }
}

/**
 * Puts a `cdk-virtual-scroll-viewport` on rows of the given heights, one number per row.
 *
 *     <cdk-virtual-scroll-viewport [cxRowHeights]="heights()">
 */
@Directive({
  selector: 'cdk-virtual-scroll-viewport[cxRowHeights]',
  providers: [
    {
      provide: VIRTUAL_SCROLL_STRATEGY,
      useFactory: (rows: RowHeights) => rows.strategy,
      deps: [forwardRef(() => RowHeights)],
    },
  ],
})
export class RowHeights implements OnChanges {
  /** The height of every row, in pixels. */
  readonly cxRowHeights = input.required<readonly number[]>();

  /**
   * Made before the inputs arrive - the viewport asks for its strategy when it is created - so the
   * fallback cannot be one of them. It is only ever used for a moment, while the data is longer
   * than the heights.
   */
  readonly strategy = new RowHeightScrollStrategy(48);

  ngOnChanges(): void {
    this.strategy.setHeights(this.cxRowHeights());
  }
}
