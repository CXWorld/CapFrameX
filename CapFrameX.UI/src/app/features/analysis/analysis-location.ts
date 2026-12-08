import { Params } from '@angular/router';

/** A stretch of a capture, in seconds from its start. */
export interface AnalysisRange {
  readonly start: number;
  readonly end: number;
}

/**
 * What the address bar says about the analysis: which record, which run, which range.
 *
 * In the URL rather than only in memory, so that a link - or a reload - opens the same numbers.
 */
export interface AnalysisLocation {
  /** The record, by id. */
  readonly record: string | null;

  /** The run as the service counts it, from zero; `null` is every run of the record together. */
  readonly run: number | null;

  /** The analysis range; `null` is the whole run. */
  readonly range: AnalysisRange | null;
}

/** Nothing chosen: the whole of every run. */
export const NO_LOCATION: AnalysisLocation = { record: null, run: null, range: null };

/**
 * Reads the query parameters.
 *
 * What does not parse is left out rather than guessed: a range that ends before it starts, or a
 * run that is not a positive whole number, is a link somebody edited by hand, and the whole capture
 * is a better answer to it than an error.
 */
export function readLocation(params: Params): AnalysisLocation {
  const record = text(params['record']);
  const run = wholeNumber(params['run']);
  const start = seconds(params['start']);
  const end = seconds(params['end']);

  return {
    record,
    // People count runs from one, and so does the link: "Run 2 of 3" is `run=2`.
    run: run !== null && run >= 1 ? run - 1 : null,
    range: start !== null && end !== null && end > start ? { start, end } : null,
  };
}

/**
 * Writes a location as query parameters.
 *
 * `null` for what is not set, which is how the router removes a parameter when it merges.
 */
export function locationParams(location: AnalysisLocation): Params {
  return {
    record: location.record,
    run: location.run === null ? null : location.run + 1,
    start: location.range ? roundSeconds(location.range.start) : null,
    end: location.range ? roundSeconds(location.range.end) : null,
  };
}

/** Whether two locations name the same numbers. */
export function sameLocation(a: AnalysisLocation, b: AnalysisLocation): boolean {
  return a.record === b.record && a.run === b.run && sameRange(a.range, b.range);
}

/** Whether two ranges cover the same stretch, to the millisecond the URL keeps. */
export function sameRange(a: AnalysisRange | null, b: AnalysisRange | null): boolean {
  if (a === null || b === null) {
    return a === b;
  }

  return roundSeconds(a.start) === roundSeconds(b.start) && roundSeconds(a.end) === roundSeconds(b.end);
}

/**
 * A time as the URL keeps it: to the millisecond.
 *
 * A zoom ends wherever the pointer was let go, at a fraction of a pixel; fifteen digits of that in
 * a link are noise, and a millisecond is finer than any frame.
 */
export function roundSeconds(value: number): number {
  return Math.round(value * 1000) / 1000;
}

function text(value: unknown): string | null {
  return typeof value === 'string' && value.trim() !== '' ? value.trim() : null;
}

function wholeNumber(value: unknown): number | null {
  const parsed = typeof value === 'string' && /^\d+$/.test(value.trim()) ? Number(value) : NaN;

  return Number.isSafeInteger(parsed) ? parsed : null;
}

function seconds(value: unknown): number | null {
  const parsed = typeof value === 'string' && value.trim() !== '' ? Number(value) : NaN;

  return Number.isFinite(parsed) && parsed >= 0 ? parsed : null;
}
