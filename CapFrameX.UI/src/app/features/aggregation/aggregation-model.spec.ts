import { AggregationPreviewDto, AggregationRunDto } from '../../data-access/aggregation-contracts';
import { RecordSummaryDto } from '../../data-access/contracts';
import {
  chosenResult,
  deviationStrip,
  formatDeviation,
  formatFps,
  formatWhen,
  outlierSummary,
  resultCaption,
  runRows,
} from './aggregation-model';

const NOW = new Date(2026, 11, 8, 16, 30);

function record(id: string, extra: Partial<RecordSummaryDto> = {}): RecordSummaryDto {
  return {
    id,
    name: `CapFrameX-Cyberpunk2077.exe-${id}`,
    gameName: 'Cyberpunk 2077',
    processName: 'Cyberpunk2077',
    createdAt: new Date(2026, 11, 8, 16, 2).toISOString(),
    durationSeconds: 60,
    runCount: 1,
    frameCount: 8496,
    sparkline: [],
    hasPcLatency: false,
    hasDisplayChange: false,
    comment: 'RT Ultra, DLSS Q',
    ...extra,
  };
}

function run(id: string, deviation: number | null, outlier = false, extra: Partial<AggregationRunDto> = {}): AggregationRunDto {
  return { recordId: id, record: record(id), average: 141.6, second: 99.1, third: 86.4, deviation, outlier, leftOut: null, ...extra };
}

function preview(extra: Partial<AggregationPreviewDto> = {}): AggregationPreviewDto {
  return {
    gameName: 'Cyberpunk 2077',
    processName: 'Cyberpunk2077.exe',
    options: { secondMetric: 'p1', thirdMetric: 'p0dot2', relatedMetric: 'second', outlierPercentage: 3 },
    runs: [run('a', 0.2), run('b', -0.2), run('c', -6.6, true), run('d', 0.7)],
    median: 98.9,
    counted: 4,
    outliers: 1,
    canAggregate: true,
    reason: null,
    result: { average: 140.4, second: 97.3, third: 83.0, runs: 4, frames: 33_702, durationSeconds: 240 },
    withoutOutliers: { average: 141.6, second: 99.0, third: 86.4, runs: 3, frames: 25_488, durationSeconds: 180 },
    ...extra,
  };
}

describe('aggregation model', () => {
  it('writes frame rates with the digits the service rounded to, and a dash for none', () => {
    expect(formatFps(141.6)).toBe('141.6');
    expect(formatFps(99)).toBe('99.0');
    expect(formatFps(86.45)).toBe('86.45');
    expect(formatFps(null)).toBe('–');
    expect(formatFps(Number.NaN)).toBe('–');
  });

  it('writes a deviation with its sign, a minus as a minus', () => {
    expect(formatDeviation(0.24)).toBe('+0.2 %');
    expect(formatDeviation(-6.57)).toBe('−6.6 %');
    expect(formatDeviation(0.01)).toBe('±0.0 %');
  });

  it('names a moment by the time today and by the date otherwise', () => {
    expect(formatWhen(new Date(2026, 11, 8, 16, 2).toISOString(), NOW)).toBe('16:02');
    expect(formatWhen(new Date(2026, 10, 20, 15, 4).toISOString(), NOW)).toBe('20 Nov · 15:04');
    expect(formatWhen(new Date(2025, 10, 20, 15, 4).toISOString(), NOW)).toBe('20 Nov 2025 · 15:04');
    expect(formatWhen('not a date', NOW)).toBe('');
  });

  it('turns the runs into rows: counted, outlier, or left out with the reason', () => {
    const left = run('e', null, false, {
      record: record('e', { gameName: 'Starfield', comment: 'New Atlantis' }),
      average: null,
      second: null,
      third: null,
      leftOut: 'Recorded from Starfield.exe.',
    });
    const rows = runRows(preview({ runs: [run('a', 0.2), run('c', -6.6, true), left] }), NOW);

    expect(rows.map((row) => row.kind)).toEqual(['counted', 'outlier', 'left-out']);
    expect(rows[0]).toMatchObject({ title: 'RT Ultra, DLSS Q', meta: '16:02 · 8,496 frames', average: '141.6', deviation: '+0.2 %' });
    expect(rows[1].deviation).toBe('−6.6 %');
    expect(rows[2]).toMatchObject({ title: 'New Atlantis', leftOut: 'Recorded from Starfield.exe.', deviation: null, average: '–' });
  });

  it('names a run by its comment, else its game, else its file, and says how many runs a record holds', () => {
    const rows = runRows(
      preview({
        runs: [
          run('a', 0, false, { record: record('a', { comment: '  ' }) }),
          run('b', 0, false, { record: record('b', { comment: null, gameName: null, runCount: 3 }) }),
          run('c', null, false, { record: null, leftOut: 'This record is not in the library any more.' }),
        ],
      }),
      NOW,
    );

    expect(rows.map((row) => row.title)).toEqual(['Cyberpunk 2077', 'CapFrameX-Cyberpunk2077.exe-b', 'A record that is gone']);
    expect(rows[1].meta).toBe('16:02 · 8,496 frames · 3 runs');
  });

  it('places the runs on a strip that reaches twice the percentage, or past the furthest run', () => {
    const strip = deviationStrip(preview(), NOW)!;

    // −6.6 % lies past −6 %, so the strip reaches 8 % either way.
    expect(strip.reach).toBe(8);
    expect(strip.bandStart).toBeCloseTo(31.25);
    expect(strip.bandWidth).toBeCloseTo(37.5);
    [51.25, 48.75, 8.75, 54.375].forEach((at, index) => expect(strip.marks[index].at).toBeCloseTo(at, 6));
    expect(strip.marks.map((mark) => mark.outlier)).toEqual([false, false, true, false]);
    expect(strip.marks[2].label).toBe('16:02 · −6.6 % · outlier');

    const close = deviationStrip(preview({ runs: [run('a', 0.5), run('b', -0.5)] }), NOW)!;

    expect(close.reach).toBe(6);
  });

  it('draws no strip below two runs that count', () => {
    expect(deviationStrip(preview({ runs: [run('a', null)] }))).toBeNull();
  });

  it('shows the result without the outliers unless asked to keep them, as 1.x offers both', () => {
    const offered = preview();

    expect(chosenResult(offered, false)?.runs).toBe(3);
    expect(chosenResult(offered, true)?.runs).toBe(4);
    expect(resultCaption(offered, false)).toBe('Aggregated result · 3 of 4 runs · 25,488 frames · 180.0 s');
    expect(resultCaption(offered, true)).toBe('Aggregated result · all 4 runs · 33,702 frames · 240.0 s');

    // Without a choice - no outliers, or nothing but outliers - every run counts.
    const plain = preview({ outliers: 0, withoutOutliers: null });

    expect(chosenResult(plain, false)?.runs).toBe(4);
  });

  it('says what the outliers are, and that every run counts where every run is one', () => {
    expect(outlierSummary(preview())).toBe('1 outlier on P1, beyond 3 %');
    expect(outlierSummary(preview({ outliers: 0 }))).toBeNull();
    expect(
      outlierSummary(preview({ outliers: 2, counted: 2, options: { secondMetric: 'p1', thirdMetric: 'p0dot2', relatedMetric: 'average', outlierPercentage: 1 } })),
    ).toBe('Every run lies beyond 1 % on Avg, so all of them count');
  });
});
