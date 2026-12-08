import { ReportColumnDto, ReportRowDto } from '../../data-access/report-contracts';
import {
  formatCell,
  localDecimal,
  moveColumn,
  reportFileName,
  shownColumns,
  sortRows,
  tableCsv,
  tableText,
  withColumn,
} from './report-format';

function column(key: string, kind: ReportColumnDto['kind'], extra: Partial<ReportColumnDto> = {}): ReportColumnDto {
  return { key, name: key, label: key, group: 'frameRate', kind, unit: null, digits: kind === 'number' ? 1 : null, description: '', ...extra };
}

const GAME = column('game', 'text', { label: 'Game Name', group: 'capture' });
const DATE = column('date', 'date', { label: 'Creation date', group: 'capture' });
const TIME = column('time', 'time', { label: 'Creation time', group: 'capture' });
const COMMENT = column('comment', 'text', { label: 'Comment', group: 'capture' });
const AVERAGE = column('average', 'number', { label: 'Average FPS' });
const P1 = column('p1', 'number', { label: 'P1 FPS' });
const FRAMES = column('frames', 'integer', { label: '# samples', digits: 0 });
const ALL = [GAME, DATE, TIME, FRAMES, COMMENT, AVERAGE, P1];
const CATALOGUE = ALL.slice(1).map((entry) => entry.key);

function row(id: string, values: ReportRowDto['values'], error?: string): ReportRowDto {
  return { id, values, error };
}

/** A local time stamp as the service writes them, so the expected day and time do not depend on the zone. */
function local(year: number, month: number, day: number, hours: number, minutes: number): string {
  return new Date(year, month - 1, day, hours, minutes).toISOString();
}

describe('report format', () => {
  it('shows the game first and then the settings columns the report knows, in their order', () => {
    expect(shownColumns(ALL, ['p1', 'gone', 'average', 'game']).map((entry) => entry.key)).toEqual(['game', 'p1', 'average']);
  });

  it('puts a column shown again where the catalogue has it among the shown ones', () => {
    expect(withColumn(['date', 'average'], 'comment', true, CATALOGUE)).toEqual(['date', 'comment', 'average']);
    expect(withColumn(['average', 'date'], 'p1', true, CATALOGUE)).toEqual(['average', 'p1', 'date']);
    expect(withColumn(['average'], 'date', true, CATALOGUE)).toEqual(['date', 'average']);
    expect(withColumn(['average', 'p1'], 'average', false, CATALOGUE)).toEqual(['p1']);
    expect(withColumn(['average'], 'average', true, CATALOGUE)).toEqual(['average']);
  });

  it('moves a column a place, and not past either end', () => {
    expect(moveColumn(['date', 'average', 'p1'], 'p1', -1)).toEqual(['date', 'p1', 'average']);
    expect(moveColumn(['date', 'average', 'p1'], 'date', 1)).toEqual(['average', 'date', 'p1']);
    expect(moveColumn(['date', 'average', 'p1'], 'date', -1)).toEqual(['date', 'average', 'p1']);
    expect(moveColumn(['date', 'average', 'p1'], 'p1', 1)).toEqual(['date', 'average', 'p1']);
  });

  it('orders by a number either way, a missing value last both times, ties as they were', () => {
    const rows = [row('a', { average: 90 }), row('b', { average: null }), row('c', { average: 120 }), row('d', { average: 90 })];

    expect(sortRows(rows, AVERAGE, 'ascending').map((entry) => entry.id)).toEqual(['a', 'd', 'c', 'b']);
    expect(sortRows(rows, AVERAGE, 'descending').map((entry) => entry.id)).toEqual(['c', 'a', 'd', 'b']);
  });

  it('orders text as a reader does, and a time column by the time of day', () => {
    const games = [row('a', { game: 'Doom 2' }), row('b', { game: 'doom 10' }), row('c', { game: 'Cyberpunk 2077' })];
    const times = [
      row('a', { time: local(2026, 11, 20, 21, 5) }),
      row('b', { time: local(2026, 11, 21, 8, 30) }),
      row('c', { time: local(2026, 11, 19, 14, 0) }),
    ];

    expect(sortRows(games, GAME, 'ascending').map((entry) => entry.id)).toEqual(['c', 'a', 'b']);
    expect(sortRows(times, TIME, 'ascending').map((entry) => entry.id)).toEqual(['b', 'c', 'a']);
    expect(sortRows(times, { ...DATE, key: 'time' }, 'ascending').map((entry) => entry.id)).toEqual(['c', 'a', 'b']);
  });

  it('writes a number to its column places and nothing for a missing one', () => {
    expect(formatCell(AVERAGE, 104.8)).toBe('104.8');
    expect(formatCell(AVERAGE, 60)).toBe('60.0');
    expect(formatCell(FRAMES, 6291)).toBe('6291');
    expect(formatCell(AVERAGE, null)).toBe('');
    expect(formatCell(COMMENT, undefined)).toBe('');
    expect(formatCell(COMMENT, '8P + 16E')).toBe('8P + 16E');
  });

  it('copies tab-separated with the headings 1.x writes, the reader decimal separator and the average last', () => {
    const table = {
      columns: [GAME, DATE, TIME, COMMENT, AVERAGE],
      rows: [
        row('a', { game: 'Cyberpunk 2077', date: local(2026, 10, 26, 20, 18), time: local(2026, 10, 26, 20, 18), comment: '8P\t+ 16E', average: 104.8 }),
        row('b', { game: 'Doom', date: local(2026, 11, 2, 7, 5), time: local(2026, 11, 2, 7, 5), comment: null, average: 211 }),
      ],
      average: { average: 157.9 },
    };

    expect(tableText(table, { headings: true, decimal: ',' })).toBe(
      'Game Name\tCreation date\tCreation time\tComment\tAverage FPS\n' +
        'Cyberpunk 2077\t2026-10-26\t20:18\t8P + 16E\t104,8\n' +
        'Doom\t2026-11-02\t07:05\t\t211,0\n' +
        'Average of 2\t\t\t\t157,9\n',
    );
    expect(tableText({ ...table, average: null }, { headings: false }).split('\n')[0]).toBe('Cyberpunk 2077\t2026-10-26\t20:18\t8P + 16E\t104.8');
  });

  it('saves CSV with commas, a point, quotes where a cell needs them and CRLF line ends', () => {
    const csv = tableCsv({
      columns: [GAME, COMMENT, AVERAGE],
      rows: [row('a', { game: 'Doom, Eternal', comment: 'says "hi"', average: 99.95 }), row('b', { game: 'Quake', comment: null, average: null })],
      average: null,
    });

    expect(csv).toBe('Game Name,Comment,Average FPS\r\n"Doom, Eternal","says ""hi""",100.0\r\nQuake,,\r\n');
  });

  it('names the file by when it was saved, and knows the decimal separator of a language', () => {
    expect(reportFileName(new Date(2026, 11, 8, 15, 4))).toBe('capframex-report_2026-12-08_1504.csv');
    expect(localDecimal('de-DE')).toBe(',');
    expect(localDecimal('en-US')).toBe('.');
  });
});
