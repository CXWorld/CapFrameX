import { AnalysisRange } from './analysis-location';

/**
 * How the analysis writes times and counts.
 *
 * Formatting only: every number here arrived from the service, and nothing is rounded before it is
 * shown except to the digits a person reads.
 */

/** "60.0 s", or "2 min 05 s" once a capture runs longer than ten minutes. */
export function formatDuration(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) {
    return '—';
  }

  if (seconds < 600) {
    return `${seconds.toFixed(1)} s`;
  }

  const minutes = Math.floor(seconds / 60);

  return `${minutes} min ${String(Math.round(seconds - minutes * 60)).padStart(2, '0')} s`;
}

/** "8,538 frames". */
export function formatFrames(count: number, locale?: string): string {
  return `${count.toLocaleString(locale ?? 'en-US')} frame${count === 1 ? '' : 's'}`;
}

/** "12.0–48.5 s". */
export function formatRange(range: AnalysisRange): string {
  return `${range.start.toFixed(1)}–${range.end.toFixed(1)} s`;
}

/** "today at 16:10", "yesterday at 21:14", or "20 Nov 2026 at 16:10". */
export function formatCaptured(iso: string, now: Date = new Date()): string {
  const when = new Date(iso);

  if (Number.isNaN(when.getTime())) {
    return '';
  }

  const time = when.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
  const days = Math.round((startOfDay(now) - startOfDay(when)) / 86_400_000);

  if (days === 0) {
    return `today at ${time}`;
  }

  if (days === 1) {
    return `yesterday at ${time}`;
  }

  const date = when.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });

  return `${date} at ${time}`;
}

/** A value with the digits a tile shows; a dash where there is none. */
export function formatValue(value: number | null | undefined, digits = 1): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '—' : value.toFixed(digits);
}

function startOfDay(date: Date): number {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime();
}
