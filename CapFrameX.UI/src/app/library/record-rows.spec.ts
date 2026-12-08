import { RecordSummaryDto } from '../data-access/contracts';
import {
  LEAD_SECTION_ROW_HEIGHT,
  LibraryRow,
  MORE_ROW_HEIGHT,
  RECORD_ROW_HEIGHT,
  SECTION_ROW_HEIGHT,
  buildRows,
  rowHeight,
} from './record-rows';

/** A record taken at a local time, of a game. */
function taken(id: string, when: Date, gameName: string | null = 'Doom'): RecordSummaryDto {
  return {
    id,
    name: id,
    gameName,
    createdAt: when.toISOString(),
    durationSeconds: 60,
    runCount: 1,
    frameCount: 6000,
    sparkline: [],
    hasPcLatency: false,
    hasDisplayChange: false,
  };
}

/** The section labels, in order. */
function labels(rows: LibraryRow[]): string[] {
  return rows.filter((row) => row.kind === 'section').map((row) => row.label);
}

describe('buildRows', () => {
  // A Wednesday afternoon in the middle of a month, in local time like the list itself.
  const now = new Date(2026, 11, 16, 15, 0);
  const at = (day: number, month = 11, year = 2026) => new Date(year, month, day, 12, 0);

  it('divides recent captures by how long ago they were taken', () => {
    const rows = buildRows(
      [
        taken('today', at(16)),
        taken('yesterday', at(15)),
        taken('monday', at(14)),
        taken('last-week', at(9)),
        taken('this-month', at(3)),
        taken('november', at(20, 10)),
        taken('last-year', at(20, 10, 2025)),
      ],
      'recent',
      true,
      now,
    );

    expect(labels(rows)).toEqual([
      'Today',
      'Yesterday',
      'This week',
      'Last week',
      'Earlier this month',
      new Date(2026, 10, 1).toLocaleDateString(undefined, { month: 'long', year: 'numeric' }),
      new Date(2025, 10, 1).toLocaleDateString(undefined, { month: 'long', year: 'numeric' }),
    ]);
  });

  it('leaves out of a card what its section already says', () => {
    const rows = buildRows([taken('today', at(16)), taken('monday', at(14)), taken('old', at(3))], 'recent', true, now);
    const when = rows.filter((row) => row.kind === 'record').map((row) => row.when);

    expect(when).toEqual(['time', 'weekday', 'date']);
  });

  it('has no days before yesterday in this week on a Monday', () => {
    const monday = new Date(2026, 11, 14, 9, 0);
    const rows = buildRows([taken('sunday', at(13)), taken('saturday', at(12))], 'recent', true, monday);

    // Sunday is yesterday, Saturday is last week - not "this week".
    expect(labels(rows)).toEqual(['Yesterday', 'Last week']);
  });

  it('puts last week before the month section when last week began in the month before', () => {
    const second = new Date(2026, 11, 2, 9, 0);
    const rows = buildRows([taken('late-november', at(25, 10)), taken('mid-november', at(15, 10))], 'recent', true, second);

    expect(labels(rows)[0]).toBe('Last week');
    expect(labels(rows)).toHaveLength(2);
  });

  it('gives every day a section of its own in the date grouping', () => {
    const rows = buildRows([taken('a', at(16)), taken('b', at(16)), taken('c', at(15)), taken('d', at(3))], 'date', true, now);

    expect(labels(rows)).toEqual([
      'Today',
      'Yesterday',
      at(3).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' }),
    ]);
  });

  it('counts the captures of a game once its section is complete', () => {
    const records = [
      taken('a', at(16), 'Cyberpunk 2077'),
      taken('b', at(15), 'Cyberpunk 2077'),
      taken('c', at(14), 'Doom'),
      taken('d', at(13), null),
    ];

    const partial = buildRows(records, 'game', false, now);
    const sections = partial.filter((row) => row.kind === 'section');

    expect(sections.map((row) => [row.label, row.count])).toEqual([
      ['Cyberpunk 2077', 2],
      ['Doom', 1],
      // The last section may go on in the next page, so it does not say how many it holds yet.
      ['No game recorded', null],
    ]);

    const complete = buildRows(records, 'game', true, now).filter((row) => row.kind === 'section');

    expect(complete.at(-1)?.count).toBe(1);
  });

  it('draws no sections where the order has none', () => {
    const rows = buildRows([taken('a', at(16)), taken('b', at(3))], 'none', true, now);

    expect(rows.map((row) => row.kind)).toEqual(['record', 'record']);
  });

  it('ends in a row for the next page while there is more', () => {
    const rows = buildRows([taken('a', at(16))], 'recent', false, now);

    expect(rows.at(-1)?.kind).toBe('more');
    expect(rows.map(rowHeight)).toEqual([LEAD_SECTION_ROW_HEIGHT, RECORD_ROW_HEIGHT, MORE_ROW_HEIGHT]);
  });

  it('gives a label further down the list more room above it than the first', () => {
    const rows = buildRows([taken('a', at(16)), taken('b', at(15))], 'recent', true, now);

    expect(rows.map(rowHeight)).toEqual([LEAD_SECTION_ROW_HEIGHT, RECORD_ROW_HEIGHT, SECTION_ROW_HEIGHT, RECORD_ROW_HEIGHT]);
  });

  it('keys every row uniquely', () => {
    const rows = buildRows(
      [taken('a', at(16), 'Doom'), taken('b', at(16), 'Quake'), taken('c', at(16), 'Doom')],
      'game',
      true,
      now,
    );

    // The order returned to Doom: two labels, two keys.
    expect(new Set(rows.map((row) => row.key)).size).toBe(rows.length);
  });
});
