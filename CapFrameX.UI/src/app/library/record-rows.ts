import { RecordSummaryDto } from '../data-access/contracts';

/** A card's height plus the gap below it. Fixed, so the virtual list knows every row's place. */
export const RECORD_ROW_HEIGHT = 52;

/** The gap below a card, inside its row. */
export const RECORD_GAP = 2;

/** The last row while more records exist than the list holds: where the next page appears. */
export const MORE_ROW_HEIGHT = 36;

/** One capture. */
export interface RecordRow {
  readonly kind: 'record';
  readonly key: string;
  readonly record: RecordSummaryDto;
}

/** The end of what is loaded, while there is more. */
export interface MoreRow {
  readonly kind: 'more';
  readonly key: string;
}

export type LibraryRow = RecordRow | MoreRow;

/** The rows of the list: every record, and a last one while the list is not complete. */
export function buildRows(records: readonly RecordSummaryDto[], complete: boolean): LibraryRow[] {
  const rows: LibraryRow[] = records.map((record) => ({ kind: 'record', key: record.id, record }));

  if (!complete) {
    rows.push({ kind: 'more', key: 'more' });
  }

  return rows;
}

/** How tall a row is, in pixels. */
export function rowHeight(row: LibraryRow): number {
  return row.kind === 'record' ? RECORD_ROW_HEIGHT : MORE_ROW_HEIGHT;
}
