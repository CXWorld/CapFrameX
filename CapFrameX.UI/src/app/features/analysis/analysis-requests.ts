import { AnalysisRange, roundSeconds } from './analysis-location';

/** What one analysis asks the service for, beyond the record. */
export interface AnalysisQueryState {
  readonly run: number | null;
  readonly range: AnalysisRange | null;
  readonly metrics?: readonly string[] | null;
}

/**
 * The address of one analysis, as a string.
 *
 * A string on purpose. A resource asks again whenever its request changes, and a request object
 * built afresh is a change even when it says the same thing; two equal strings are not. So the
 * stores derive these in a `computed`, and a tick that changes nothing the service would see
 * sends nothing.
 */
export function analysisUrl(id: string, state: AnalysisQueryState): string {
  const params = new URLSearchParams();

  if (state.run !== null) {
    params.set('run', String(state.run));
  }

  if (state.range) {
    params.set('start', String(roundSeconds(state.range.start)));
    params.set('end', String(roundSeconds(state.range.end)));
  }

  if (state.metrics && state.metrics.length > 0) {
    params.set('metrics', state.metrics.join(','));
  }

  return withQuery(`/api/records/${encodeURIComponent(id)}/analysis`, params);
}

/**
 * The address of the curves behind the chart.
 *
 * Always the whole run: the chart and the brush under it show all of it, and the analysis range is
 * marked on them rather than cut out of them, so that it can be moved.
 */
export function seriesUrl(id: string, run: number | null, kinds: readonly string[]): string {
  const params = new URLSearchParams();

  if (run !== null) {
    params.set('run', String(run));
  }

  params.set('kinds', kinds.join(','));

  return withQuery(`/api/records/${encodeURIComponent(id)}/series`, params);
}

function withQuery(path: string, params: URLSearchParams): string {
  const query = params.toString();

  // Commas are left as they are: the service splits on them, and `%2C` in a URL that a person
  // reads in the network panel only hides what was asked for.
  return query ? `${path}?${query.replaceAll('%2C', ',')}` : path;
}
