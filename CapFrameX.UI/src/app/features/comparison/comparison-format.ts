/**
 * How the comparison writes its numbers. Formatting only: every value arrived from the service.
 */

/** The metrics for which a lower value is the better one: a spread, not a rate. */
const LOWER_IS_BETTER = new Set(['adaptivestd']);

/** Whether a smaller value of the metric is the better one. */
export function lowerIsBetter(key: string): boolean {
  return LOWER_IS_BETTER.has(key.toLowerCase());
}

/** A value with one decimal, as 1.x rounds frame rates by default; a dash where there is none. */
export function formatValue(value: number | null | undefined, digits = 1): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '—' : value.toFixed(digits);
}

/** "0.2 %". */
export function formatPercent(value: number | null | undefined): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '—' : `${value.toFixed(1)} %`;
}

/** A share of the variances, to the hundredth the service rounds to: 0.05 % above 12 ms is worth reading. */
export function formatVariance(percent: number): string {
  return `${percent.toFixed(2)} %`;
}

/** What a group of the variances covers, as 1.x names them: "< 2 ms", "2–4 ms", "> 12 ms". */
export function varianceRange(group: { readonly fromMs: number; readonly toMs?: number | null }): string {
  if (group.toMs === null || group.toMs === undefined) {
    return `> ${group.fromMs} ms`;
  }

  return group.fromMs === 0 ? `< ${group.toMs} ms` : `${group.fromMs}–${group.toMs} ms`;
}

/** How a difference reads: better, worse, or the same to the digit shown. */
export type Tone = 'good' | 'bad' | 'even';

export interface Difference {
  /** "−1.6 %", "+3.2 %", "±0.0 %". */
  readonly text: string;
  readonly tone: Tone;

  /** The difference in percent, unrounded. */
  readonly percent: number;
}

/**
 * How far a value lies from the baseline's, in percent of the baseline's: 1.x's relative mode,
 * which writes 97.3 % where this writes −2.7 %, as the mockup does.
 *
 * Nothing where either value is missing or the baseline's is zero.
 */
export function difference(value: number | null, baseline: number | null, key: string): Difference | null {
  if (value === null || baseline === null || !Number.isFinite(value) || !Number.isFinite(baseline) || baseline === 0) {
    return null;
  }

  const percent = (value / baseline - 1) * 100;
  const rounded = Math.round(percent * 10) / 10;

  if (rounded === 0) {
    return { text: '±0.0 %', tone: 'even', percent };
  }

  const better = lowerIsBetter(key) ? rounded < 0 : rounded > 0;

  return {
    text: `${rounded > 0 ? '+' : '−'}${Math.abs(rounded).toFixed(1)} %`,
    tone: better ? 'good' : 'bad',
    percent,
  };
}
