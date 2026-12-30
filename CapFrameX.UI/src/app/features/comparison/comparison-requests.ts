import { FrameSamples } from './comparison-state';

/** A stretch of every capture, in seconds from its start. */
export interface ComparisonRange {
  readonly start: number;
  readonly end: number;
}

/** The address of a record's detail. */
export function detailAddress(id: string): string {
  return `/api/records/${encodeURIComponent(id)}`;
}

/**
 * The address of one record's numbers.
 *
 * Without outlier removal, whatever the analysis settings say: 1.x's comparison computes every
 * metric over the frames as they are (`GetFrametimeTimeWindow(..., ERemoveOutlierMethod.None)`).
 * The same seconds are cut from every record, as 1.x's range slider does, through the analysis'
 * own `start` and `end`.
 */
export function analysisAddress(id: string, metrics: readonly string[], range: ComparisonRange | null, samples: FrameSamples): string {
  const params = new URLSearchParams();

  params.set('metrics', metrics.join(','));
  params.set('outliers', 'None');

  if (range) {
    params.set('start', String(round(range.start)));
    params.set('end', String(round(range.end)));
  }

  if (samples === 'displaychange') {
    params.set('samples', samples);
  }

  return withQuery(`${detailAddress(id)}/analysis`, params);
}

/**
 * The address of one record's frame times, those of its presents or those of the display.
 *
 * Always the whole capture: the chart shows all of it and marks the range, as the analysis view
 * does, so the range can be moved. Frame times only; the frame rate is their reciprocal, worked
 * out on the page rather than sent a second time.
 */
export function seriesAddress(id: string, samples: FrameSamples): string {
  return `${detailAddress(id)}/series?kinds=${samples === 'displaychange' ? 'displaychange' : 'frametimes'}`;
}

/** Seconds as the address writes them: to a thousandth, which is finer than a frame. */
export function round(seconds: number): number {
  return Math.round(seconds * 1000) / 1000;
}

function withQuery(path: string, params: URLSearchParams): string {
  // Commas are left as they are: the service splits on them, and `%2C` only hides what was asked.
  return `${path}?${params.toString().replaceAll('%2C', ',')}`;
}
