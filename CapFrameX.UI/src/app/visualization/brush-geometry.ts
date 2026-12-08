import { ChartWindow } from './chart-window';

/** What a press on the brush takes hold of. */
export type BrushGrip = 'start' | 'end' | 'move' | 'new';

/** The lowest and highest value of each pixel column; `NaN` where a column holds no value. */
export interface Envelope {
  readonly min: Float32Array;
  readonly max: Float32Array;
}

/**
 * Folds a curve into one lowest and one highest value per pixel column.
 *
 * The brush is a few hundred pixels wide and a capture a few hundred thousand frames long, so it
 * draws what each column holds rather than every frame: a spike stays visible however narrow the
 * column, because the column's highest value is the spike.
 */
export function envelope(
  x: ArrayLike<number>,
  values: ArrayLike<number | null>,
  domain: ChartWindow,
  columns: number,
): Envelope {
  const count = Math.max(1, Math.floor(columns));
  const min = new Float32Array(count).fill(NaN);
  const max = new Float32Array(count).fill(NaN);
  const scale = count / (domain.end - domain.start);
  const length = Math.min(x.length, values.length);

  for (let index = 0; index < length; index++) {
    const value = values[index];

    if (value === null || !Number.isFinite(value)) {
      continue;
    }

    const column = Math.min(count - 1, Math.max(0, Math.floor((x[index] - domain.start) * scale)));

    if (!(value >= min[column])) {
      min[column] = value;
    }

    if (!(value <= max[column])) {
      max[column] = value;
    }
  }

  return { min, max };
}

/**
 * The top of the brush's scale.
 *
 * Not simply the highest value: one 400 ms stall in a capture of 7 ms frames would flatten
 * everything else into a line along the floor, and the overview exists to show where the rest of
 * the capture went. A spike above this ceiling is drawn cut off at the top, which still says that
 * it is there.
 */
export function overviewCeiling(columnMaxima: Float32Array): number {
  const values = Array.from(columnMaxima).filter((value) => Number.isFinite(value));

  if (values.length === 0) {
    return 1;
  }

  values.sort((a, b) => a - b);

  const highest = values[values.length - 1];
  const typical = values[Math.floor((values.length - 1) * 0.95)];
  const ceiling = Math.min(highest, typical * 1.6);

  return ceiling > 0 ? ceiling : highest > 0 ? highest : 1;
}

/**
 * Which part of the selection a press at `px` takes hold of.
 *
 * An edge within `tolerance` pixels resizes, the inside moves, the outside starts a new selection.
 * A selection narrower than two tolerances is moved from its middle third, so it can still be
 * dragged as a whole.
 */
export function gripAt(px: number, left: number, right: number, tolerance: number): BrushGrip {
  const reach = Math.min(tolerance, (right - left) / 3);

  if (Math.abs(px - left) <= reach) {
    return 'start';
  }

  if (Math.abs(px - right) <= reach) {
    return 'end';
  }

  return px > left && px < right ? 'move' : 'new';
}

/**
 * The window after a drag.
 *
 * @param origin    the window when the press began
 * @param anchor    where the press began, in the axis's unit
 * @param current   where the pointer is now
 * @param minSpan   the narrowest window allowed; a resize stops there instead of turning around
 */
export function dragWindow(
  grip: BrushGrip,
  origin: ChartWindow,
  anchor: number,
  current: number,
  domain: ChartWindow,
  minSpan: number,
): ChartWindow {
  const at = clamp(current, domain.start, domain.end);

  switch (grip) {
    case 'move': {
      const span = origin.end - origin.start;
      const start = clamp(origin.start + (current - anchor), domain.start, domain.end - span);

      return { start, end: start + span };
    }
    case 'start':
      return { start: Math.min(at, origin.end - minSpan), end: origin.end };
    case 'end':
      return { start: origin.start, end: Math.max(at, origin.start + minSpan) };
    default: {
      const from = clamp(anchor, domain.start, domain.end);
      let start = Math.min(from, at);
      let end = Math.max(from, at);

      if (end - start < minSpan) {
        end = Math.min(start + minSpan, domain.end);
        start = end - minSpan;
      }

      return { start, end };
    }
  }
}

/**
 * The window moved so that its middle lies at `at`, keeping its width.
 *
 * What a click beside the selection does: the part of the capture somebody points at comes into
 * view, at the zoom they had.
 */
export function centredWindow(origin: ChartWindow, at: number, domain: ChartWindow): ChartWindow {
  const span = origin.end - origin.start;
  const start = clamp(at - span / 2, domain.start, domain.end - span);

  return { start, end: start + span };
}

/** The window after one press of an arrow key on a grip. */
export function stepWindow(
  grip: Exclude<BrushGrip, 'new'>,
  origin: ChartWindow,
  step: number,
  domain: ChartWindow,
  minSpan: number,
): ChartWindow {
  const anchor = grip === 'end' ? origin.end : origin.start;

  return dragWindow(grip, origin, anchor, anchor + step, domain, minSpan);
}

/** The narrowest window the brush allows: a five-hundredth of the capture. */
export function minimumSpan(domain: ChartWindow): number {
  return (domain.end - domain.start) / 500;
}

function clamp(value: number, low: number, high: number): number {
  return Math.min(Math.max(value, low), Math.max(low, high));
}
