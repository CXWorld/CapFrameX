/**
 * What the service sends and accepts about reports, kept in step with
 * `CapFrameX.Service.Contracts/Report`.
 */

/** What a report is asked for: `POST /api/report`. */
export interface ReportRequest {
  /** The records, one row each, in the order the rows should have. */
  ids: readonly string[];

  /** Whether power comes from a power measurement device; absent follows the settings. */
  usePmdValues?: boolean;
}

/** How a column's values are written and compared. */
export type ReportColumnKind = 'text' | 'date' | 'time' | 'integer' | 'number';

/** The groups the column picker shows. */
export type ReportColumnGroup = 'capture' | 'frameRate' | 'frameTiming' | 'power' | 'sensors';

/** One column a report can show. */
export interface ReportColumnDto {
  key: string;

  /** What a heading says, in the vocabulary of the 2.0 views. */
  name: string;

  /** What CapFrameX 1.x calls the column when it copies the table. */
  label: string;

  group: ReportColumnGroup;
  kind: ReportColumnKind;
  unit: string | null;

  /** The decimal places of a number. */
  digits: number | null;

  /** What it means, for a heading's tool tip. */
  description: string;
}

/** A cell: text, an ISO 8601 time stamp for a date or a time, a number, or nothing. */
export type ReportValue = string | number | null;

/** One row: one record. */
export interface ReportRowDto {
  id: string;

  /** The value per column key; a column the capture cannot fill is missing or null. */
  values: Readonly<Record<string, ReportValue>>;

  /** Why the capture could not be read; the row then holds its description only. */
  error?: string | null;
}

/** A report. */
export interface ReportResponse {
  /** Every column, the game first, in the order the settings start from. */
  columns: readonly ReportColumnDto[];

  /** One row per record asked for, in the order asked for. */
  rows: readonly ReportRowDto[];

  /** 1.x's row of averages, or null with fewer than two rows that could be read. */
  average: Readonly<Record<string, ReportValue>> | null;
}

/** The report section of the settings. */
export interface ReportSettingsDto {
  /** The columns shown after the game, by key, in order. */
  columns: readonly string[];
  showAverageRow: boolean;
  usePmdValues: boolean;
}

/** Changes to the report section; a field left out is left alone. */
export interface ReportSettingsPatch {
  columns?: readonly string[];
  showAverageRow?: boolean;
  usePmdValues?: boolean;
  resetColumns?: boolean;
}
