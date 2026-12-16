import { ChartWindow } from './chart-window';

/**
 * The arithmetic of `cx-multi-chart`, apart from uPlot so it can be tested without a canvas.
 */

/** Where a plot draws, in canvas pixels, and the values at its edges. */
export interface PlotGeometry {
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
  readonly xMin: number;
  readonly xMax: number;
  readonly yMin: number;
  readonly yMax: number;
}

/**
 * Folds the points `from` to `to` of a curve into one column per pixel: x, top and height, three
 * numbers a column, in canvas pixels. A column spans its points and the last point of the column
 * before it, so neighbouring columns touch and the curve reads as one line.
 */
export function foldColumns(
  x: ArrayLike<number>,
  y: ArrayLike<number>,
  from: number,
  to: number,
  plot: PlotGeometry,
): Float32Array {
  const xScale = plot.width / (plot.xMax - plot.xMin);
  const yScale = plot.height / (plot.yMax - plot.yMin);
  const out = new Float32Array((Math.ceil(plot.width) + 3) * 3);
  let count = 0;
  let column = Math.round(plot.left + (x[from] - plot.xMin) * xScale);
  let low = plot.top + (plot.yMax - y[from]) * yScale;
  let high = low;
  let last = low;

  for (let index = from + 1; index <= to && count + 6 <= out.length; index++) {
    const px = Math.round(plot.left + (x[index] - plot.xMin) * xScale);
    const py = plot.top + (plot.yMax - y[index]) * yScale;

    if (px !== column) {
      out[count++] = column;
      out[count++] = low;
      out[count++] = high - low;

      // The next column starts where this one ended, so the two touch.
      column = px;
      low = Math.min(last, py);
      high = Math.max(last, py);
    } else if (py < low) {
      low = py;
    } else if (py > high) {
      high = py;
    }

    last = py;
  }

  out[count++] = column;
  out[count++] = low;
  out[count++] = high - low;

  return out.subarray(0, count);
}

/** The last index whose x is at or before `value`, by bisection; -1 before the first. */
export function lastIndexAtOrBefore(x: ArrayLike<number>, value: number): number {
  let low = 0;
  let high = x.length - 1;
  let found = -1;

  while (low <= high) {
    const middle = (low + high) >> 1;

    if (x[middle] <= value) {
      found = middle;
      low = middle + 1;
    } else {
      high = middle - 1;
    }
  }

  return found;
}

/**
 * Lays legend entries out in rows, left to right: which entries each row holds, by index.
 *
 * An entry wider than a row stands alone in it; nothing is dropped.
 *
 * @param widths The width of each entry.
 * @param available The width of a row.
 * @param gap The space between two entries of a row.
 */
export function wrapLegend(widths: readonly number[], available: number, gap: number): number[][] {
  const rows: number[][] = [];
  let row: number[] = [];
  let used = 0;

  widths.forEach((width, index) => {
    const needed = row.length === 0 ? width : used + gap + width;

    if (row.length > 0 && needed > available) {
      rows.push(row);
      row = [index];
      used = width;
    } else {
      row.push(index);
      used = needed;
    }
  });

  if (row.length > 0) {
    rows.push(row);
  }

  return rows;
}

/** From the first x of any curve to the last of any. */
export function domainOfAll(series: readonly { readonly x: ArrayLike<number> }[]): ChartWindow | null {
  let start = Infinity;
  let end = -Infinity;

  for (const curve of series) {
    if (curve.x.length > 0) {
      start = Math.min(start, curve.x[0]);
      end = Math.max(end, curve.x[curve.x.length - 1]);
    }
  }

  return Number.isFinite(start) && Number.isFinite(end) && end > start ? { start, end } : null;
}

