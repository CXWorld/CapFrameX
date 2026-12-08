/** A stretch of the x axis, in its own unit. */
export interface ChartWindow {
  readonly start: number;
  readonly end: number;
}

/** Where a chart draws its curves, in CSS pixels from its own left edge. */
export interface PlotBox {
  readonly left: number;
  readonly width: number;
}

/** The first and the last value of an x axis, or nothing when it is empty. */
export function domainOf(x: ArrayLike<number>): ChartWindow | null {
  if (x.length === 0) {
    return null;
  }

  const start = x[0];
  const end = x[x.length - 1];

  return Number.isFinite(start) && Number.isFinite(end) && end > start ? { start, end } : null;
}

/**
 * A window as a caller should hold it: `null` where it shows everything.
 *
 * "Everything" is a state of its own rather than the current first and last frame, so that a view
 * which shows the whole capture keeps doing so when the capture turns out to be longer - another
 * run, a capture that was still being written.
 */
export function normalizeWindow(window: ChartWindow | null, domain: ChartWindow | null): ChartWindow | null {
  if (window === null || domain === null) {
    return null;
  }

  const tolerance = (domain.end - domain.start) * 1e-6;
  const start = Math.max(window.start, domain.start);
  const end = Math.min(window.end, domain.end);

  if (start <= domain.start + tolerance && end >= domain.end - tolerance) {
    return null;
  }

  return end > start ? { start, end } : null;
}

/** Whether two windows are the same, to a millionth of the shorter one. */
export function sameWindow(a: ChartWindow | null, b: ChartWindow | null): boolean {
  if (a === null || b === null) {
    return a === b;
  }

  const tolerance = Math.max(Math.min(a.end - a.start, b.end - b.start) * 1e-6, 1e-9);

  return Math.abs(a.start - b.start) <= tolerance && Math.abs(a.end - b.end) <= tolerance;
}
