import { ReportColumnDto, ReportColumnGroup, ReportRowDto, ReportValue } from '../../data-access/report-contracts';

/**
 * What the report table shows, sorts, copies and saves.
 *
 * Plain functions over what the service sent, so each can be tested without a browser: nothing
 * here computes a number, it only lays the numbers out.
 */

/** The game: the first column, always shown, and the row's name. */
export const GAME = 'game';

/** The picker's groups, in its order. */
export const COLUMN_GROUPS: readonly { readonly id: ReportColumnGroup; readonly label: string }[] = [
  { id: 'capture', label: 'Capture' },
  { id: 'frameRate', label: 'Frame rate' },
  { id: 'frameTiming', label: 'Frame timing' },
  { id: 'power', label: 'Power' },
  { id: 'sensors', label: 'Sensors' },
];

export type SortDirection = 'ascending' | 'descending';

/** Which column the rows are ordered by, and which way; none keeps the order they were chosen in. */
export interface ReportSort {
  readonly key: string;
  readonly direction: SortDirection;
}

/** The columns shown: the game, then the settings' columns the report knows, in their order. */
export function shownColumns(all: readonly ReportColumnDto[], keys: readonly string[]): ReportColumnDto[] {
  const byKey = new Map(all.map((column) => [column.key, column]));
  const game = byKey.get(GAME);
  const shown = keys.filter((key) => key !== GAME).map((key) => byKey.get(key));

  return [...(game ? [game] : []), ...shown.filter((column): column is ReportColumnDto => !!column)];
}

/**
 * The settings' columns with one shown or hidden. A column shown again goes beside its neighbour in
 * the catalogue - after the shown column that comes closest before it there, else first - rather
 * than at the end, so turning a column off and on leaves the table as it was.
 */
export function withColumn(keys: readonly string[], key: string, shown: boolean, catalogue: readonly string[]): string[] {
  if (!shown) {
    return keys.filter((candidate) => candidate !== key);
  }

  if (keys.includes(key)) {
    return [...keys];
  }

  const place = catalogue.indexOf(key);
  let after = -1;
  let nearest = -1;

  keys.forEach((candidate, index) => {
    const at = catalogue.indexOf(candidate);

    if (at >= 0 && at < place && at > nearest) {
      nearest = at;
      after = index;
    }
  });

  return [...keys.slice(0, after + 1), key, ...keys.slice(after + 1)];
}

/** The settings' columns with one moved by a place to the left (-1) or the right (+1). */
export function moveColumn(keys: readonly string[], key: string, delta: -1 | 1): string[] {
  const from = keys.indexOf(key);
  const to = from + delta;

  if (from < 0 || to < 0 || to >= keys.length) {
    return [...keys];
  }

  const moved = [...keys];
  [moved[from], moved[to]] = [moved[to], moved[from]];

  return moved;
}

/** The rows in the order of one column. Cells without a value go last either way; ties keep their order. */
export function sortRows(rows: readonly ReportRowDto[], column: ReportColumnDto, direction: SortDirection): ReportRowDto[] {
  const sign = direction === 'ascending' ? 1 : -1;

  return rows
    .map((row, index) => ({ row, index }))
    .sort((a, b) => {
      const left = a.row.values[column.key] ?? null;
      const right = b.row.values[column.key] ?? null;

      if (left === null || right === null) {
        return left === right ? a.index - b.index : left === null ? 1 : -1;
      }

      return sign * compare(column, left, right) || a.index - b.index;
    })
    .map((entry) => entry.row);
}

function compare(column: ReportColumnDto, left: string | number, right: string | number): number {
  switch (column.kind) {
    case 'number':
    case 'integer':
      return Number(left) - Number(right);
    case 'time':
      // A column of times of day orders by the time of day, and a day before another at the same minute.
      return minuteOfDay(left) - minuteOfDay(right) || Date.parse(String(left)) - Date.parse(String(right));
    case 'date':
      return Date.parse(String(left)) - Date.parse(String(right));
    default:
      return String(left).localeCompare(String(right), undefined, { numeric: true, sensitivity: 'base' });
  }
}

function minuteOfDay(value: string | number): number {
  const date = new Date(String(value));

  return date.getHours() * 60 + date.getMinutes();
}

const DATE = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
const TIME = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });

/** A cell as the table shows it; an empty string where there is no value. */
export function formatCell(column: ReportColumnDto, value: ReportValue | undefined): string {
  if (value === null || value === undefined || value === '') {
    return '';
  }

  switch (column.kind) {
    case 'number':
    case 'integer':
      return typeof value === 'number' ? value.toFixed(column.digits ?? 0) : String(value);
    case 'date':
      return when(value, (date) => DATE.format(date));
    case 'time':
      return when(value, (date) => TIME.format(date));
    default:
      return String(value);
  }
}

/** Where the table is copied or saved, a day and a time a spreadsheet reads in every language. */
function dataCell(column: ReportColumnDto, value: ReportValue | undefined, decimal: string): string {
  if (value === null || value === undefined) {
    return '';
  }

  switch (column.kind) {
    case 'number':
    case 'integer':
      return typeof value === 'number' ? value.toFixed(column.digits ?? 0).replace('.', decimal) : String(value);
    case 'date':
      return when(value, (date) => `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`);
    case 'time':
      return when(value, (date) => `${pad(date.getHours())}:${pad(date.getMinutes())}`);
    default:
      return String(value);
  }
}

function when(value: string | number, format: (date: Date) => string): string {
  const date = new Date(String(value));

  return Number.isNaN(date.getTime()) ? String(value) : format(date);
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

/** What the row of averages is called in its first cell. */
export function averageLabel(rows: number): string {
  return `Average of ${rows}`;
}

/** The decimal separator of the reader's language, which a spreadsheet pasted into expects. */
export function localDecimal(locale?: string): string {
  return new Intl.NumberFormat(locale).formatToParts(1.5).find((part) => part.type === 'decimal')?.value ?? '.';
}

/** What a table is laid out from: the columns and rows on screen, and the row of averages if shown. */
export interface ReportTable {
  readonly columns: readonly ReportColumnDto[];
  readonly rows: readonly ReportRowDto[];
  readonly average: Readonly<Record<string, ReportValue>> | null;
}

/**
 * The table as text, tab-separated, as 1.x copies it: a line per row, the headings first if asked,
 * named as 1.x names them so a spreadsheet made from either lines up, numbers with the reader's
 * decimal separator as 1.x writes them. Tabs and line breaks inside a cell become spaces.
 */
export function tableText(table: ReportTable, options: { readonly headings: boolean; readonly decimal?: string }): string {
  const decimal = options.decimal ?? '.';
  const cell = (text: string) => text.replace(/[\t\r\n]+/g, ' ');
  const lines = layOut(table, (column, value) => cell(dataCell(column, value, decimal)));

  return `${(options.headings ? lines : lines.slice(1)).map((line) => line.join('\t')).join('\n')}\n`;
}

/**
 * The table as CSV: commas, a point as the decimal separator, a cell in quotes where it holds a
 * comma, a quote or a line break (RFC 4180), lines ending in CRLF as the analysis's CSV does.
 */
export function tableCsv(table: ReportTable): string {
  const quote = (text: string) => (/[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text);
  const lines = layOut(table, (column, value) => quote(dataCell(column, value, '.')));

  return `${lines.map((line) => line.join(',')).join('\r\n')}\r\n`;
}

function layOut(table: ReportTable, cell: (column: ReportColumnDto, value: ReportValue | undefined) => string): string[][] {
  const lines = [table.columns.map((column) => cell(textColumn, column.label))];

  for (const row of table.rows) {
    lines.push(table.columns.map((column) => cell(column, row.values[column.key])));
  }

  if (table.average) {
    const average = table.average;

    lines.push(
      table.columns.map((column) =>
        column.key === GAME ? cell(textColumn, averageLabel(table.rows.filter((row) => !row.error).length)) : cell(column, average[column.key]),
      ),
    );
  }

  return lines;
}

const textColumn: ReportColumnDto = {
  key: '',
  name: '',
  label: '',
  group: 'capture',
  kind: 'text',
  unit: null,
  digits: null,
  description: '',
};

/** "capframex-report_2026-12-08_1530.csv": when it was saved, so two reports do not overwrite each other. */
export function reportFileName(now: Date): string {
  return `capframex-report_${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}_${pad(now.getHours())}${pad(now.getMinutes())}.csv`;
}
