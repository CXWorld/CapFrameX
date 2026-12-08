import { AggregationPreviewDto, AggregationResultDto, AggregationRunDto, RelatedMetric } from '../../data-access/aggregation-contracts';
import { metricShortName } from '../../data-access/capture-contracts';

/**
 * How the aggregation view puts the service's preview into words and places.
 *
 * Plain functions over the preview: every number arrived from the service, which computed it as
 * CapFrameX 1.x does, and nothing here is rounded except to the digits a person reads.
 */

/** One row of the run table. */
export interface RunRow {
  readonly id: string;

  /** What the run is called: its comment, else its game, else its file. */
  readonly title: string;

  /** When it was captured and how long it is. */
  readonly meta: string;

  /** `counted`, `outlier`, or `left-out` with the reason. */
  readonly kind: 'counted' | 'outlier' | 'left-out';
  readonly average: string;
  readonly second: string;
  readonly third: string;

  /** "+0.2 %", or nothing where there is no median to deviate from. */
  readonly deviation: string | null;
  readonly leftOut: string | null;
}

/** A run's place on the deviation strip, from 0 (left edge) to 100 (right edge). */
export interface StripMark {
  readonly id: string;
  readonly at: number;
  readonly outlier: boolean;
  readonly label: string;
}

/** The deviation strip: the band of the outlier percentage around the median, one mark per run. */
export interface DeviationStrip {
  /** How far the strip reaches either way, in per cent. */
  readonly reach: number;

  /** Where the band starts, from the left edge in per cent of the strip. */
  readonly bandStart: number;
  readonly bandWidth: number;
  readonly marks: readonly StripMark[];
}

/** "141.6": the digits the service rounded to, at least one; a dash where there is no value. */
export function formatFps(value: number | null | undefined): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '–' : FPS.format(value);
}

/** "+0.2 %", "−6.6 %": the sign always, the minus a minus. */
export function formatDeviation(value: number): string {
  const rounded = Math.round(value * 10) / 10;
  const sign = rounded > 0 ? '+' : rounded < 0 ? '−' : '±';

  return `${sign}${Math.abs(rounded).toFixed(1)} %`;
}

/** "8,496 frames". */
export function formatFrames(count: number): string {
  return `${COUNT.format(count)} frame${count === 1 ? '' : 's'}`;
}

/** "180.0 s", or "12 min 05 s" once it runs longer than ten minutes. */
export function formatDuration(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds < 0) {
    return '–';
  }

  if (seconds < 600) {
    return `${seconds.toFixed(1)} s`;
  }

  const minutes = Math.floor(seconds / 60);

  return `${minutes} min ${String(Math.round(seconds - minutes * 60)).padStart(2, '0')} s`;
}

/** "16:02" today, "8 Dec · 16:02" on another day, "8 Dec 2025 · 16:02" in another year. */
export function formatWhen(iso: string, now: Date = new Date()): string {
  const when = new Date(iso);

  if (Number.isNaN(when.getTime())) {
    return '';
  }

  const time = TIME.format(when);

  if (sameDay(when, now)) {
    return time;
  }

  return `${(when.getFullYear() === now.getFullYear() ? DATE : DATE_OF_YEAR).format(when)} · ${time}`;
}

/** A metric's short name, as the run history prints it: "Avg", "P1", "P0.2". */
export function metricName(key: string): string {
  return metricShortName(key);
}

/** The key of the metric the outlier analysis compares. */
export function relatedKey(related: RelatedMetric, second: string, third: string): string {
  return related === 'second' ? second : related === 'third' ? third : 'average';
}

/** The rows of the run table, in the order the captures were chosen. */
export function runRows(preview: AggregationPreviewDto, now: Date = new Date()): RunRow[] {
  return preview.runs.map((run) => ({
    id: run.recordId,
    title: runTitle(run),
    meta: runMeta(run, now),
    kind: run.leftOut ? 'left-out' : run.outlier ? 'outlier' : 'counted',
    average: formatFps(run.average),
    second: formatFps(run.second),
    third: formatFps(run.third),
    deviation: run.deviation === null || run.deviation === undefined ? null : formatDeviation(run.deviation),
    leftOut: run.leftOut ?? null,
  }));
}

/** What a run is called: what the list calls a card under its game's section. */
export function runTitle(run: AggregationRunDto): string {
  const record = run.record;

  if (!record) {
    return 'A record that is gone';
  }

  return record.comment?.trim() || record.gameName || record.name;
}

/** "16:02 · 8,496 frames", with the runs a record holds where it holds several. */
export function runMeta(run: AggregationRunDto, now: Date = new Date()): string {
  const record = run.record;

  if (!record) {
    return '';
  }

  const parts = [formatWhen(record.createdAt, now), formatFrames(record.frameCount)];

  if (record.runCount > 1) {
    parts.push(`${record.runCount} runs`);
  }

  return parts.filter((part) => part !== '').join(' · ');
}

/**
 * The deviation strip.
 *
 * It reaches twice the outlier percentage either way, or a little further than the furthest run,
 * so the band sits in the middle half where nothing is far off and every mark stays on the strip.
 */
export function deviationStrip(preview: AggregationPreviewDto, now: Date = new Date()): DeviationStrip | null {
  const counted = preview.runs.filter((run) => !run.leftOut && run.deviation !== null && run.deviation !== undefined);

  if (counted.length < 2) {
    return null;
  }

  const percentage = preview.options.outlierPercentage;
  const furthest = Math.max(...counted.map((run) => Math.abs(run.deviation!)));
  const reach = Math.max(2 * percentage, Math.ceil(furthest + 0.5));
  const place = (deviation: number) => ((deviation + reach) / (2 * reach)) * 100;

  return {
    reach,
    bandStart: place(-percentage),
    bandWidth: place(percentage) - place(-percentage),
    marks: counted.map((run) => ({
      id: run.recordId,
      at: place(run.deviation!),
      outlier: run.outlier,
      label: `${formatWhen(run.record?.createdAt ?? '', now) || runTitle(run)} · ${formatDeviation(run.deviation!)}${run.outlier ? ' · outlier' : ''}`,
    })),
  };
}

/** Which result the view shows and saving writes: without the outliers unless asked to keep them. */
export function chosenResult(preview: AggregationPreviewDto, includeOutliers: boolean): AggregationResultDto | null {
  return preview.withoutOutliers && !includeOutliers ? preview.withoutOutliers : (preview.result ?? null);
}

/** "3 of 4 runs, the outlier left out", or "all 4 runs". */
export function resultCaption(preview: AggregationPreviewDto, includeOutliers: boolean): string {
  const result = chosenResult(preview, includeOutliers);

  if (!result) {
    return '';
  }

  const length = `${formatFrames(result.frames)} · ${formatDuration(result.durationSeconds)}`;

  if (result.runs === preview.counted) {
    return `Aggregated result · all ${result.runs} runs · ${length}`;
  }

  return `Aggregated result · ${result.runs} of ${preview.counted} runs · ${length}`;
}

/** What the outliers are, for the heading: "1 outlier on P1, beyond 3 %". */
export function outlierSummary(preview: AggregationPreviewDto): string | null {
  if (preview.outliers === 0) {
    return null;
  }

  const options = preview.options;
  const metric = metricName(relatedKey(options.relatedMetric, options.secondMetric, options.thirdMetric));

  // 1.x aggregates every run when every run is an outlier: there is nothing to leave out then.
  if (preview.outliers === preview.counted) {
    return `Every run lies beyond ${options.outlierPercentage} % on ${metric}, so all of them count`;
  }

  return `${preview.outliers} outlier${preview.outliers === 1 ? '' : 's'} on ${metric}, beyond ${options.outlierPercentage} %`;
}

const FPS = new Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 2, useGrouping: false });
const COUNT = new Intl.NumberFormat('en-US');
const TIME = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });
const DATE = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });
const DATE_OF_YEAR = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });

function sameDay(a: Date, b: Date): boolean {
  return a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
}
