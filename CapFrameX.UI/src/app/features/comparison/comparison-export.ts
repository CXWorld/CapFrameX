import { difference } from './comparison-format';

/**
 * What the comparison's Export menu writes.
 *
 * Plain functions over what the view shows, as the analysis's export is: nothing here computes a
 * statistic, it lays the view's numbers out for another program - and can be tested without a
 * browser. A difference is the one the table shows, rounded as the table rounds it.
 */

/** A metric of the comparison, as a column. */
export interface ExportMetric {
  readonly key: string;

  /** What the table's heading calls it ("Avg", "P1"). */
  readonly label: string;
}

/** One capture of the comparison, as a row. */
export interface ExportCapture {
  readonly label: string;
  readonly game: string;

  /** When it was captured, as an ISO 8601 time stamp. */
  readonly createdAt: string;
  readonly baseline: boolean;

  /** The value of each metric, in their order; null where there is none. */
  readonly values: readonly (number | null)[];

  /** The share of the time lost to stutters, in percent. */
  readonly stutter: number | null;
  readonly frames: number | null;

  /** Its variances in percent, in the order of the table's ranges; empty where there are none. */
  readonly variances: readonly number[];
}

/** The comparison as the table of its own shows it. */
export interface ExportTable {
  /** What the numbers are made of ("Presents"). */
  readonly source: string;
  readonly metrics: readonly ExportMetric[];

  /** What each of the variances covers ("< 2 ms"). */
  readonly ranges: readonly string[];
  readonly captures: readonly ExportCapture[];
}

/** A cell before it is written: text, a number with its digits, or nothing. */
type Cell = string | { readonly number: number; readonly digits: number } | null;

function lines(table: ExportTable): Cell[][] {
  const baseline = table.captures.find((capture) => capture.baseline) ?? null;
  const number = (value: number | null | undefined, digits: number): Cell =>
    value === null || value === undefined || !Number.isFinite(value) ? null : { number: value, digits };

  const header: Cell[] = [
    'Capture',
    'Game',
    'Captured',
    'Baseline',
    'Source',
    // Every metric of a comparison is a frame rate, as the view says beside its chips.
    ...table.metrics.map((metric) => `${metric.label} (fps)`),
    ...table.metrics.map((metric) => `${metric.label} vs. baseline (%)`),
    'Stutter (%)',
    'Frames',
    // With a plain hyphen: a spreadsheet that takes the file for its own code page garbles a dash.
    ...table.ranges.map((range) => `Variance ${range.replace('–', '-')} (%)`),
  ];

  const rows = table.captures.map<Cell[]>((capture) => [
    capture.label,
    capture.game,
    stamp(capture.createdAt),
    capture.baseline ? 'yes' : '',
    table.source,
    ...capture.values.map((value) => number(value, 1)),
    ...table.metrics.map((metric, at) => {
      // The baseline is the measure, not measured: its cells stay empty, as its row has no badge.
      const delta = baseline && !capture.baseline ? difference(capture.values[at], baseline.values[at], metric.key) : null;

      return delta ? number(Math.round(delta.percent * 10) / 10, 1) : null;
    }),
    number(capture.stutter, 1),
    number(capture.frames, 0),
    ...table.ranges.map((_, at) => number(capture.variances[at], 2)),
  ]);

  return [header, ...rows];
}

function write(cell: Cell, decimal: string): string {
  if (cell === null) {
    return '';
  }

  return typeof cell === 'string' ? cell : cell.number.toFixed(cell.digits).replace('.', decimal);
}

/**
 * The table as CSV: commas, a point as the decimal separator, a cell in quotes where it holds a
 * comma, a quote or a line break (RFC 4180), lines ending in CRLF - as the report's CSV.
 */
export function comparisonCsv(table: ExportTable): string {
  const quote = (text: string) => (/[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text);

  return `${lines(table)
    .map((line) => line.map((cell) => quote(write(cell, '.'))).join(','))
    .join('\r\n')}\r\n`;
}

/**
 * The table as text for the clipboard: tab-separated, a line per capture, numbers with the reader's
 * decimal separator so a spreadsheet pasted into reads them. Tabs and line breaks inside a cell
 * become spaces.
 */
export function comparisonText(table: ExportTable, decimal = '.'): string {
  const cell = (text: string) => text.replace(/[\t\r\n]+/g, ' ');

  return `${lines(table)
    .map((line) => line.map((value) => cell(write(value, decimal))).join('\t'))
    .join('\n')}\n`;
}

/**
 * "comparison_285K-core-configurations_frame-times_2026-12-16_0915.png": what is compared, which
 * part of it, and when it was exported - two exports should not overwrite each other.
 */
export function comparisonFileName(title: string, part: string | null, now: Date, extension: string): string {
  const when = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}_${pad(now.getHours())}${pad(now.getMinutes())}`;
  const name = ['comparison', slug(title), part ? slug(part) : '', when].filter((piece) => piece !== '').join('_');

  return `${name}.${extension}`;
}

/** The decimal separator of the reader's language, which a spreadsheet pasted into expects. */
export function localDecimal(locale?: string): string {
  return new Intl.NumberFormat(locale).formatToParts(1.5).find((part) => part.type === 'decimal')?.value ?? '.';
}

function slug(text: string): string {
  return text
    .replace(/[^\w.-]+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^-|-$/g, '');
}

/** "2026-10-26 20:18", in the reader's time zone: a day and a time a spreadsheet reads in every language. */
function stamp(iso: string): string {
  const when = new Date(iso);

  return Number.isNaN(when.getTime())
    ? ''
    : `${when.getFullYear()}-${pad(when.getMonth() + 1)}-${pad(when.getDate())} ${pad(when.getHours())}:${pad(when.getMinutes())}`;
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}
