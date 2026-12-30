/** The two ends of a value axis. */
export type AxisRange = readonly [low: number, high: number];

/** How an axis is laid around its values. */
export interface RangeOptions {
  /** Whether the axis starts at zero, as it does for power. */
  readonly zeroBased?: boolean;

  /** The least the axis spans, so that a steady reading looks steady and its last digit is no mountain. */
  readonly minimumSpan: number;
}

/** A step an axis can be read by, at least as large as a number: 1, 2, 5, 10, 20, 50 and so on. */
function stepFor(value: number): number {
  const power = Math.pow(10, Math.floor(Math.log10(value)));

  return ([1, 2, 5].find((step) => step * power >= value * (1 - 1e-9)) ?? 10) * power;
}

/** The axis for values between two ends: round ends, with a margin over and under the lines. */
export function roundRange(minimum: number, maximum: number, options: RangeOptions): AxisRange {
  const fromZero = options.zeroBased === true && minimum >= 0;
  const missing = Math.max(options.minimumSpan - (maximum - (fromZero ? 0 : minimum)), 0);
  const low = fromZero ? 0 : minimum - missing / 2;
  const high = fromZero ? maximum + missing : maximum + missing / 2;
  const margin = (high - low) * 0.08;
  const step = stepFor((high - low) / 5);

  // The margin is for what is measured. Where the least span made room already, it needs none.
  const bottom = fromZero ? 0 : Math.min(low, minimum - margin);
  const top = Math.max(high, maximum + margin);

  return [Math.floor(bottom / step + 1e-9) * step, Math.ceil(top / step - 1e-9) * step];
}

/**
 * The axis for the next draw of a chart that moves: the one it has, for as long as that fits.
 *
 * An axis that follows its values closely redraws the whole curve whenever a peak enters or leaves
 * the window - the lines jump although nothing was measured that would explain it. This one grows
 * when a value does not fit, and shrinks only when half of it would do.
 */
export function steadyRange(previous: AxisRange | null, minimum: number, maximum: number, options: RangeOptions): AxisRange {
  const next = roundRange(minimum, maximum, options);

  if (previous && minimum >= previous[0] && maximum <= previous[1] && next[1] - next[0] > (previous[1] - previous[0]) / 2) {
    return previous;
  }

  return next;
}
