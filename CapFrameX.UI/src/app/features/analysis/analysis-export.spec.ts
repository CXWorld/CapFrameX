import { AnalysisDetailsDto, AnalysisSeriesDto } from '../../data-access/analysis-contracts';
import { RecordDetailDto } from '../../data-access/contracts';
import { exportFileName, recordJson, seriesCsv, statisticsText } from './analysis-export';

const DETAIL = {
  summary: { id: 'abc', name: 'Cyberpunk2077', gameName: 'Cyberpunk 2077', createdAt: new Date(2026, 10, 20, 16, 10).toISOString() },
  info: {},
  runs: [],
  chips: [],
  source: { indexVersion: 2 },
} as unknown as RecordDetailDto;

const SERIES: AnalysisSeriesDto = {
  time: [0, 0.007, 0.0141],
  frametimes: [7, 7.1, 6.9],
  displayChange: [6.9, null, 7.0],
  pcLatency: [null, null, null],
  window: { startSeconds: 0, endSeconds: 0.0141, frameCount: 3, run: null },
};

const ANALYSIS = {
  metrics: [
    { key: 'average', label: 'Avg', name: 'Average', value: 142.3, unit: 'fps', milliseconds: 7.03 },
    { key: 'adaptiveStd', label: 'Adp STDEV', name: 'Adaptive std. dev.', value: 11.8, unit: 'fps', milliseconds: null },
  ],
  percentiles: [
    { key: 'p99', label: 'P99', name: 'P99', value: 214.3, unit: 'fps', milliseconds: 4.7 },
    { key: 'average', label: 'Avg', name: 'Average', value: 142.3, unit: 'fps', milliseconds: 7.03 },
  ],
  framePacing: { smoothPercent: 98.6, stutterPercent: 1, lowFpsPercent: 0.4, spikeCount: 3, smoothSeconds: 59.2, stutterSeconds: 0.6, lowFpsSeconds: 0.24 },
  pcLatency: { averageMs: 32.6, p99Ms: 41.8 },
} as unknown as AnalysisDetailsDto;

describe('the analysis exports', () => {
  it('name a file after the game, the time and the part of it', () => {
    expect(exportFileName(DETAIL, { run: null, range: null }, 'csv')).toBe('Cyberpunk-2077_2026-11-20_1610.csv');
    expect(exportFileName(DETAIL, { run: 1, range: { start: 5, end: 12.46 } }, 'png')).toBe(
      'Cyberpunk-2077_2026-11-20_1610_run-2_5.0-12.5s.png',
    );
  });

  it('write the frames as CSV, with an empty cell where a frame has no value and no empty column', () => {
    expect(seriesCsv(SERIES)).toBe(
      'TimeInSeconds,MsBetweenPresents,MsBetweenDisplayChange\r\n0,7,6.9\r\n0.007,7.1,\r\n0.0141,6.9,7\r\n',
    );
  });

  it('write the record, the analysis and the frames as JSON, the run counted from one', () => {
    const json = JSON.parse(recordJson(DETAIL, ANALYSIS, SERIES, { run: 1, range: null }));

    expect(json.run).toBe(2);
    expect(json.record.summary.id).toBe('abc');
    expect(json.analysis.metrics[0].value).toBe(142.3);
    expect(json.frames.frametimes).toEqual([7, 7.1, 6.9]);
  });

  it('copy the statistics a line each, tab-separated, every metric once', () => {
    const lines = statisticsText(ANALYSIS).trimEnd().split('\n');

    expect(lines).toEqual([
      'Average\t142.3 fps\t7.0 ms',
      'Adaptive std. dev.\t11.8 fps\t',
      'P99\t214.3 fps\t4.7 ms',
      'Smooth\t98.6 %\t59.2 s',
      'Stuttering\t1.0 %\t0.6 s',
      'Low FPS\t0.4 %\t0.2 s',
      'Spikes\t3',
      'PC latency average\t32.6 ms',
      'PC latency P99\t41.8 ms',
    ]);
  });
});
