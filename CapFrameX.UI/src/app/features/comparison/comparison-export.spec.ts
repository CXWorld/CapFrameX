import { ExportTable, comparisonCsv, comparisonFileName, comparisonText } from './comparison-export';

const TABLE: ExportTable = {
  source: 'Presents',
  metrics: [
    { key: 'average', label: 'Avg' },
    { key: 'p1', label: 'P1' },
  ],
  ranges: ['< 2 ms', '2–4 ms', '> 4 ms'],
  captures: [
    {
      label: '8P + 16E',
      game: 'Cyberpunk 2077',
      createdAt: new Date(2026, 9, 26, 20, 18).toISOString(),
      baseline: true,
      values: [104.31, 84.2],
      stutter: 0.3,
      frames: 6288,
      variances: [97.5, 2.46, 0.04],
    },
    {
      label: '6P, "no E"',
      game: 'Cyberpunk 2077',
      createdAt: new Date(2026, 9, 27, 9, 5).toISOString(),
      baseline: false,
      values: [76.8, null],
      stutter: null,
      frames: null,
      variances: [],
    },
  ],
};

describe('comparisonCsv', () => {
  it('writes a row per capture with its values and its differences to the baseline', () => {
    expect(comparisonCsv(TABLE).split('\r\n')).toEqual([
      'Capture,Game,Captured,Baseline,Source,Avg (fps),P1 (fps),Avg vs. baseline (%),P1 vs. baseline (%),Stutter (%),Frames,Variance < 2 ms (%),Variance 2-4 ms (%),Variance > 4 ms (%)',
      '8P + 16E,Cyberpunk 2077,2026-10-26 20:18,yes,Presents,104.3,84.2,,,0.3,6288,97.50,2.46,0.04',
      // A label with a comma and quotes is quoted; a missing value is an empty cell.
      '"6P, ""no E""",Cyberpunk 2077,2026-10-27 09:05,,Presents,76.8,,-26.4,,,,,,',
      '',
    ]);
  });

  it('writes the differences the table shows: rounded to a tenth of a percent', () => {
    const table: ExportTable = {
      source: 'Presents',
      metrics: [{ key: 'average', label: 'Avg' }],
      ranges: [],
      captures: [
        { ...TABLE.captures[0], values: [100] },
        { ...TABLE.captures[1], values: [102.14] },
      ],
    };

    expect(comparisonCsv(table).split('\r\n')[2]).toContain(',102.1,2.1,');
  });

  it('leaves the differences out without a baseline among the captures', () => {
    const table: ExportTable = { source: 'Presents', metrics: TABLE.metrics, ranges: [], captures: [TABLE.captures[1]] };

    expect(comparisonCsv(table).split('\r\n')[1]).toBe('"6P, ""no E""",Cyberpunk 2077,2026-10-27 09:05,,Presents,76.8,,,,,');
  });
});

describe('comparisonText', () => {
  it('separates by tabs and writes numbers with the given decimal separator', () => {
    const [header, first] = comparisonText(TABLE, ',').split('\n');

    expect(header.split('\t')).toHaveLength(14);
    expect(first).toBe('8P + 16E\tCyberpunk 2077\t2026-10-26 20:18\tyes\tPresents\t104,3\t84,2\t\t\t0,3\t6288\t97,50\t2,46\t0,04');
  });

  it('keeps a label with a tab or a line break in one cell', () => {
    const table: ExportTable = { source: 'Presents', metrics: [], ranges: [], captures: [{ ...TABLE.captures[0], label: 'two\tparts\nhere' }] };

    expect(comparisonText(table).split('\n')[1].split('\t')[0]).toBe('two parts here');
  });
});

describe('comparisonFileName', () => {
  const now = new Date(2026, 11, 16, 9, 5);

  it('names what is compared, the part and when', () => {
    expect(comparisonFileName('285K core configurations', 'Frame times', now, 'png')).toBe(
      'comparison_285K-core-configurations_Frame-times_2026-12-16_0905.png',
    );
  });

  it('leaves out what it has no name for', () => {
    expect(comparisonFileName('', null, now, 'csv')).toBe('comparison_2026-12-16_0905.csv');
    expect(comparisonFileName('S.T.A.L.K.E.R. 2: Heart of Chornobyl', null, now, 'csv')).toBe(
      'comparison_S.T.A.L.K.E.R.-2-Heart-of-Chornobyl_2026-12-16_0905.csv',
    );
  });
});
