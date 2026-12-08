import { AnalysisDetailsDto, AnalysisSeriesDto } from '../../data-access/analysis-contracts';
import { RecordDetailDto } from '../../data-access/contracts';
import { AnalysisRange } from './analysis-location';

/**
 * What the export menu writes.
 *
 * Plain functions over what the service sent: an export says what the view says, so nothing here
 * computes a number, it only lays the numbers out - and can be tested without a browser.
 */

/** Which part of the record an export covers. */
export interface ExportScope {
  readonly run: number | null;
  readonly range: AnalysisRange | null;
}

/** The columns of the run as CSV: 1.x's and PresentMon's names, so other tools read them. */
const CSV_COLUMNS: readonly { readonly name: string; readonly pick: (series: AnalysisSeriesDto) => readonly (number | null)[] | null | undefined }[] = [
  { name: 'MsBetweenPresents', pick: (series) => series.frametimes },
  { name: 'MsBetweenDisplayChange', pick: (series) => series.displayChange },
  { name: 'MsPCLatency', pick: (series) => series.pcLatency },
];

/**
 * "Cyberpunk-2077_2026-11-20_1610_run-2_5.0-12.5s.csv": the game, when it was captured, and which
 * part of it - two exports of one capture should not overwrite each other.
 */
export function exportFileName(detail: RecordDetailDto, scope: ExportScope, extension: string): string {
  const summary = detail.summary;
  const created = new Date(summary.createdAt);
  const stamp = Number.isNaN(created.getTime())
    ? ''
    : `${created.getFullYear()}-${pad(created.getMonth() + 1)}-${pad(created.getDate())}_${pad(created.getHours())}${pad(created.getMinutes())}`;
  const parts = [summary.gameName || summary.name || 'capture', stamp];

  if (scope.run !== null) {
    parts.push(`run-${scope.run + 1}`);
  }

  if (scope.range) {
    parts.push(`${scope.range.start.toFixed(1)}-${scope.range.end.toFixed(1)}s`);
  }

  const name = parts
    .filter((part) => part !== '')
    .join('_')
    .replace(/[^\w.-]+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^-|-$/g, '');

  return `${name || 'capture'}.${extension}`;
}

/**
 * The run's frames as CSV: one row per frame, the time first, then every column the capture has.
 * An empty cell where a frame has no value - a frame never displayed has no display change.
 */
export function seriesCsv(series: AnalysisSeriesDto): string {
  const columns = CSV_COLUMNS.map((column) => ({ name: column.name, values: column.pick(series) })).filter(
    (column): column is { name: string; values: readonly (number | null)[] } =>
      !!column.values && column.values.some((value) => value !== null),
  );
  const lines = [['TimeInSeconds', ...columns.map((column) => column.name)].join(',')];

  for (let index = 0; index < series.time.length; index++) {
    lines.push([series.time[index], ...columns.map((column) => column.values[index] ?? '')].join(','));
  }

  return `${lines.join('\r\n')}\r\n`;
}

/**
 * The record as JSON: what the service says about it, the analysis on screen, and the frames of
 * the analysed run - enough to read it again without the service.
 */
export function recordJson(
  detail: RecordDetailDto,
  analysis: AnalysisDetailsDto | null,
  series: AnalysisSeriesDto,
  scope: ExportScope,
): string {
  return JSON.stringify(
    {
      exportedBy: 'CapFrameX 2.0',
      run: scope.run === null ? null : scope.run + 1,
      range: scope.range,
      record: detail,
      analysis,
      frames: {
        time: series.time,
        frametimes: series.frametimes ?? null,
        displayChange: series.displayChange ?? null,
        pcLatency: series.pcLatency ?? null,
      },
    },
    null,
    2,
  );
}

/**
 * The statistics as text, a line each and tab-separated as 1.x copies them, so they paste into a
 * spreadsheet as columns: the tiles and the percentile bars with their frame time, the frame
 * pacing, the latency.
 */
export function statisticsText(analysis: AnalysisDetailsDto, digits = 1): string {
  const lines: string[] = [];
  const value = (number: number | null | undefined, unit: string) =>
    number === null || number === undefined ? '' : `${number.toFixed(digits)} ${unit}`;
  const seen = new Set<string>();

  for (const metric of [...analysis.metrics, ...(analysis.percentiles ?? [])]) {
    if (seen.has(metric.key)) {
      continue;
    }

    seen.add(metric.key);
    lines.push([metric.name || metric.label, value(metric.value, 'fps'), value(metric.milliseconds, 'ms')].join('\t'));
  }

  const pacing = analysis.framePacing;

  lines.push(['Smooth', `${pacing.smoothPercent.toFixed(1)} %`, value(pacing.smoothSeconds, 's')].join('\t'));
  lines.push(['Stuttering', `${pacing.stutterPercent.toFixed(1)} %`, value(pacing.stutterSeconds, 's')].join('\t'));
  lines.push(['Low FPS', `${pacing.lowFpsPercent.toFixed(1)} %`, value(pacing.lowFpsSeconds, 's')].join('\t'));
  lines.push(['Spikes', String(pacing.spikeCount)].join('\t'));

  if (analysis.pcLatency) {
    lines.push(['PC latency average', value(analysis.pcLatency.averageMs, 'ms')].join('\t'));
    lines.push(['PC latency P99', value(analysis.pcLatency.p99Ms, 'ms')].join('\t'));
  }

  return `${lines.join('\n')}\n`;
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}
