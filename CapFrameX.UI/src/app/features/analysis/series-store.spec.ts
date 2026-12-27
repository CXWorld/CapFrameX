import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../../core/config/runtime-config';
import { AppSettings } from '../../core/settings/app-settings';
import { RecordLibraryStore } from '../../library/record-library-store';
import { AnalysisStore } from './analysis-store';
import { SeriesStore, stutterThreshold } from './series-store';

/** jsdom has no EventSource, and the library store opens the event stream when it is created. */
class FakeEventSource {
  close(): void {
    // Nothing to close.
  }
}

const SERIES = {
  time: [0, 1, 2, 3, 4],
  frametimes: [7, 7.2, 6.9, 30, 7],
  window: { startSeconds: 0, endSeconds: 4, frameCount: 5, run: null },
};

describe('SeriesStore', () => {
  let series: SeriesStore;
  let analysis: AnalysisStore;
  let library: RecordLibraryStore;
  let http: HttpTestingController;

  beforeEach(() => {
    (globalThis as { EventSource?: unknown }).EventSource = FakeEventSource;

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
      ],
    });

    series = TestBed.inject(SeriesStore);
    analysis = TestBed.inject(AnalysisStore);
    library = TestBed.inject(RecordLibraryStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    // The tile row is a setting; the store asks for the settings on its own.
    http.match((request) => request.url === '/api/settings').forEach((request) => request.flush({}));
    http.match((request) => request.url === '/api/records').forEach((request) => request.flush({ records: [], total: 0 }));
    // The detail and the analysis of every record opened; a request a later selection cancelled
    // cannot be answered any more.
    http
      .match((request) => /^\/api\/records\/[^/]+(\/analysis.*)?$/.test(request.url))
      .filter((request) => !request.cancelled)
      .forEach((request) => request.flush({}));
    http.verify();
  });

  async function open(id: string): Promise<void> {
    library.select(id);
    await TestBed.tick();
  }

  it('asks for the whole run of the curve that is showing', async () => {
    analysis.location.set({ record: 'abc', run: 1, range: { start: 1, end: 3 } });
    await open('abc');

    http.expectOne('/api/records/abc/series?run=1&kinds=frametimes,movingaverage').flush(SERIES);
    await TestBed.tick();

    expect(series.chart()?.x.length).toBe(5);
    expect(series.overview()?.values.length).toBe(5);
  });

  it('asks for nothing on a tab the analysis already drew', async () => {
    series.show('lshape');
    await open('abc');

    http.expectNone((request) => request.url.includes('/series'));
    expect(series.overview()).toBeNull();
    expect(series.overTime()).toBe(false);
  });

  it('opens on the analysis range, and returns there when the range changes', async () => {
    analysis.location.set({ record: 'abc', run: null, range: { start: 1, end: 3 } });
    await open('abc');
    http.expectOne('/api/records/abc/series?kinds=frametimes,movingaverage').flush(SERIES);

    expect(series.view()).toEqual({ start: 1, end: 3 });
    expect(series.viewIsNewRange()).toBe(false);

    series.setView({ start: 0.5, end: 2 });
    expect(series.viewIsNewRange()).toBe(true);

    analysis.location.set({ record: 'abc', run: null, range: null });
    expect(series.view()).toBeNull();
    expect(series.viewIsNewRange()).toBe(false);
  });

  it('shows all of another record', async () => {
    await open('abc');
    http.expectOne('/api/records/abc/series?kinds=frametimes,movingaverage').flush(SERIES);
    series.setView({ start: 1, end: 2 });

    await open('def');
    http.expectOne('/api/records/def/series?kinds=frametimes,movingaverage').flush(SERIES);

    expect(series.view()).toBeNull();
  });

  it('points at the worst spike on the frame time curve only', async () => {
    await open('abc');
    http.expectOne('/api/records/abc/series?kinds=frametimes,movingaverage').flush(SERIES);
    http.expectOne('/api/records/abc/analysis').flush({
      metrics: [],
      framePacing: { smoothPercent: 99, stutterPercent: 1, lowFpsPercent: 0, spikeCount: 1, worstSpike: { timeSeconds: 3, milliseconds: 30 } },
    });
    await TestBed.tick();

    expect(series.marker()).toEqual({ x: 3, y: 30, label: '30 ms spike' });

    series.show('fps');
    expect(series.marker()).toBeNull();
    await TestBed.tick();
    http.expectOne('/api/records/abc/series?kinds=fps').flush({ ...SERIES, fps: [140, 139, 145, 33, 142] });
  });

  it('draws the moving average and the stutter threshold from the service, while they are on', async () => {
    await open('abc');
    http.expectOne('/api/records/abc/series?kinds=frametimes,movingaverage').flush({ ...SERIES, movingAverage: [7, 7.1, 7, 14, 7.2] });
    http.expectOne('/api/records/abc/analysis').flush({
      metrics: [],
      thresholds: { stutteringFactor: 2.5, stutteringThreshold: 25, outlierMethod: 'None' },
    });
    await TestBed.tick();

    expect(series.chart()?.series.map((line) => line.label)).toEqual(['Frame time', 'Moving average', 'Stutter threshold']);
    expect(Array.from(series.chart()!.series[2].values)).toEqual([17.5, 17.75, 17.5, 35, 18]);

    series.movingAverage.set(false);
    expect(series.chart()?.series.map((line) => line.label)).toEqual(['Frame time', 'Stutter threshold']);

    // Neither line on: the average is no longer asked for.
    series.stutterLine.set(false);
    await TestBed.tick();
    http.expectOne('/api/records/abc/series?kinds=frametimes').flush(SERIES);
    await TestBed.tick();
    expect(series.chart()?.series).toHaveLength(1);
  });

  it('says what the L-shape is drawn over', async () => {
    await open('abc');
    series.show('lshape');
    http
      .match((request) => /^\/api\/records\/abc\/analysis/.test(request.url))
      .forEach((request) => request.flush({ lShape: [{ x: 99, y: 60 }], distribution: [] }));
    http.match((request) => request.url === '/api/settings').forEach((request) => request.flush({ analysis: { lShapeMetric: 'Frametimes' } }));
    await vi.waitFor(() => expect(series.chart()).toMatchObject({ yUnit: 'ms', series: [{ label: 'Frame time' }] }));

    const saved = TestBed.inject(AppSettings).save({ analysis: { lShapeMetric: 'FPS' } });
    http.expectOne((request) => request.url === '/api/settings' && request.method !== 'GET').flush({ analysis: { lShapeMetric: 'FPS' } });
    await saved;
    expect(series.chart()).toMatchObject({ yUnit: 'fps', series: [{ label: 'FPS' }] });

    http.match((request) => request.url.startsWith('/api/records/abc/series')).filter((request) => !request.cancelled).forEach((request) => request.flush(SERIES));
  });

  it('scales curves over time as chosen, and fits the others', () => {
    expect(series.yAxis()).toBe('zero');

    series.yScale.set('fit');
    expect(series.yAxis()).toBe('fit');

    series.yScale.set('full');
    series.show('lshape');
    expect(series.yAxis()).toBe('fit');
  });

  it('multiplies the moving average by the stuttering factor', () => {
    expect(Array.from(stutterThreshold([4, 8], 2.5))).toEqual([10, 20]);
  });

  it('says why a capture has no display times or input lag, instead of drawing nothing', async () => {
    series.show('displaytimes');
    await open('abc');
    http.expectOne('/api/records/abc').flush({
      chips: [],
      runs: [{ index: 0, durationSeconds: 4, frameCount: 5, hasPcLatency: false, hasDisplayChange: false, hasGpuActive: false }],
    });
    http.expectOne('/api/records/abc/series?kinds=frametimes,displaychange').flush({ ...SERIES, displayChange: null });
    await TestBed.tick();

    expect(series.chart()).toBeNull();
    expect(series.missing()).toContain('no display times');

    series.show('inputlag');
    await TestBed.tick();
    expect(series.missing()).toBeNull();

    http.expectOne('/api/records/abc/series?kinds=pclatency,inputlag').flush({ ...SERIES, pcLatency: [null, null, null, null, null], inputLag: null });
    await TestBed.tick();

    expect(series.chart()).toBeNull();
    expect(series.missing()).toContain('neither');
  });

  it('draws the estimate between its bounds where the capture has it', async () => {
    series.show('inputlag');
    await open('abc');
    http.expectOne('/api/records/abc/series?kinds=pclatency,inputlag').flush({
      ...SERIES,
      pcLatency: [30, 31, null, 29, 30],
      inputLag: [null, 18, 19, null, 18],
      inputLagLowerBound: [null, 11, 12, null, 11],
      inputLagUpperBound: [null, 25, 26, null, 25],
    });
    await TestBed.tick();

    expect(series.chart()?.series.map((line) => line.label)).toEqual(['PC latency', 'Input lag estimate', 'Upper bound', 'Lower bound']);
    expect(series.overview()?.values).toEqual([30, 31, null, 29, 30]);
  });
});
