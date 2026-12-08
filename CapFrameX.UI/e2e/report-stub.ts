import { Page } from '@playwright/test';

import { Library, StubRecord } from './library-stub';

/**
 * The report endpoint and the settings' report section, answered from this file.
 *
 * Registered after `stubService` and `stubLibrary`, so its routes are asked first. The report is
 * made from the stubbed library's records the way the service makes it: every column of 1.x's
 * report for every record asked for, in the order asked, and 1.x's row of averages.
 */

type Kind = 'text' | 'date' | 'time' | 'integer' | 'number';
type Group = 'capture' | 'frameRate' | 'frameTiming' | 'power' | 'sensors';

interface Column {
  key: string;
  name: string;
  label: string;
  group: Group;
  kind: Kind;
  unit: string | null;
  digits: number | null;
  description: string;
}

const column = (key: string, name: string, label: string, group: Group, kind: Kind, unit: string | null, digits: number | null): Column => ({
  key,
  name,
  label,
  group,
  kind,
  unit,
  digits,
  description: `${name}.`,
});

const fps = (key: string, name: string, label: string) => column(key, name, label, 'frameRate', 'number', 'fps', 1);

/** The service's catalogue (`ReportColumns.Describe`), in 1.x's order. */
export const COLUMNS: readonly Column[] = [
  column('game', 'Game', 'Game Name', 'capture', 'text', null, null),
  column('date', 'Date', 'Creation date', 'capture', 'date', null, null),
  column('time', 'Time', 'Creation time', 'capture', 'time', null, null),
  column('frames', 'Frames', '# samples', 'capture', 'integer', null, 0),
  column('duration', 'Duration', 'Record time (s)', 'capture', 'number', 's', 2),
  column('cpu', 'CPU', 'CPU Name', 'capture', 'text', null, null),
  column('gpu', 'GPU', 'GPU Name', 'capture', 'text', null, null),
  column('ram', 'RAM', 'RAM', 'capture', 'text', null, null),
  column('comment', 'Comment', 'Comment', 'capture', 'text', null, null),
  fps('max', 'Max', 'Max FPS'),
  fps('p99', 'P99', 'P99 FPS'),
  fps('p95', 'P95', 'P95 FPS'),
  fps('average', 'Average', 'Average FPS'),
  fps('median', 'Median', 'Median FPS'),
  fps('p5', 'P5', 'P5 FPS'),
  fps('p1', 'P1', 'P1 FPS'),
  fps('onePercentLowAverage', '1% low', '1% low average FPS'),
  fps('onePercentLowIntegral', '1% low integral', '1% low integral FPS'),
  fps('p0dot2', 'P0.2', 'P0.2 FPS'),
  fps('p0dot1', 'P0.1', 'P0.1 FPS'),
  fps('zerodotOnePercentLowAverage', '0.1% low', '0.1% low average FPS'),
  fps('zerodotOnePercentLowIntegral', '0.1% low integral', '0.1% low integral FPS'),
  fps('min', 'Min', 'Min FPS'),
  column('animationErrorP99', 'P99 |animation error|', 'P99 |Animation Error| (ms)', 'frameTiming', 'number', 'ms', 1),
  column('animationErrorAverage', 'Average |animation error|', 'Average |Animation Error| (ms)', 'frameTiming', 'number', 'ms', 1),
  fps('adaptiveStd', 'Adaptive std. dev.', 'Adaptive STDEV'),
  column('cpuFpsPerTenWatts', 'CPU FPS / 10 W', 'CPU FPS / 10W', 'power', 'number', null, 2),
  column('gpuFpsPerTenWatts', 'GPU FPS / 10 W', 'GPU FPS / 10W', 'power', 'number', null, 2),
  column('appLatency', 'App latency', 'App latency (ms)', 'frameTiming', 'number', 'ms', 1),
  column('gpuBusyAverage', 'GPU busy', 'GPU Active Time Avg.', 'frameTiming', 'number', 'ms', 1),
  column('gpuBusyDeviation', 'GPU busy deviation', 'GPU-Busy Time Dev. (%)', 'frameTiming', 'number', '%', 1),
  column('cpuMaxThreadLoad', 'CPU max thread load', 'CPU Max Thread Usage (%)', 'sensors', 'number', '%', 0),
  column('cpuPower', 'CPU power', 'CPU Power (W)', 'power', 'number', 'W', 1),
  column('cpuClock', 'CPU clock', 'CPU Clock (MHz)', 'sensors', 'number', 'MHz', 0),
  column('cpuTemperature', 'CPU temperature', 'CPU Temp (°C)', 'sensors', 'number', '°C', 0),
  column('gpuLoad', 'GPU load', 'GPU Usage (%)', 'sensors', 'number', '%', 0),
  column('gpuPower', 'GPU power', 'GPU Power (W)', 'power', 'number', 'W', 1),
  column('gpuTbpSim', 'GPU TBP sim', 'GPU TBP Sim(W)', 'power', 'number', 'W', 1),
  column('gpuClock', 'GPU clock', 'GPU Clock (MHz)', 'sensors', 'number', 'MHz', 0),
  column('gpuTemperature', 'GPU temperature', 'GPU Temp (°C)', 'sensors', 'number', '°C', 0),
];

/** 1.x's default columns, which the service's settings start from. */
export const DEFAULT_COLUMNS = [
  'date',
  'time',
  'comment',
  'max',
  'p99',
  'p95',
  'average',
  'median',
  'p5',
  'p1',
  'onePercentLowAverage',
  'onePercentLowIntegral',
  'p0dot2',
  'p0dot1',
  'zerodotOnePercentLowAverage',
  'zerodotOnePercentLowIntegral',
  'min',
  'animationErrorP99',
  'adaptiveStd',
  'cpuFpsPerTenWatts',
  'gpuFpsPerTenWatts',
];

export interface ReportSection {
  columns: string[];
  showAverageRow: boolean;
  usePmdValues: boolean;
}

/** What the stubbed report saw, for the tests to check. */
export interface ReportService {
  readonly section: ReportSection;
  readonly requests: { ids: string[]; usePmdValues?: boolean }[];
  readonly patches: Record<string, unknown>[];

  /** Records whose capture "cannot be read". */
  readonly unreadable: Set<string>;

  /** How long the service takes to answer a report, in milliseconds. */
  delay: number;
}

export interface ReportStubOptions {
  theme?: 'light' | 'dark';
  section?: Partial<ReportSection>;
}

const round = (value: number, digits: number) => Math.round(value * 10 ** digits) / 10 ** digits;

/** A record's row, the same numbers for the same record on every run. */
export function rowValues(record: StubRecord, index: number, usePmd = false): Record<string, string | number | null> {
  const average = record.averageFps;
  const spread = 0.55 + ((index * 37) % 25) / 100;
  const sensors = index % 3 !== 2;
  const cpuPower = sensors || usePmd ? round(80 + ((index * 13) % 60) + 0.4, 1) : null;
  const gpuPower = sensors || usePmd ? round(280 + ((index * 29) % 150) + 0.3, 1) : null;

  return {
    game: record.gameName ?? record.name,
    date: record.createdAt,
    time: record.createdAt,
    frames: record.frameCount,
    duration: round(record.durationSeconds - 0.02, 2),
    cpu: record.processor,
    gpu: record.gpu,
    ram: '32 GB DDR5-6400',
    comment: record.comment,
    max: round(average * 1.7, 1),
    p99: round(average * 1.27, 1),
    p95: round(average * 1.15, 1),
    average,
    median: round(average * 1.01, 1),
    p5: round(average * 0.86, 1),
    p1: round(average * spread, 1),
    onePercentLowAverage: round(average * spread * 0.94, 1),
    onePercentLowIntegral: round(average * spread * 0.97, 1),
    p0dot2: round(average * spread * 0.88, 1),
    p0dot1: round(average * spread * 0.83, 1),
    zerodotOnePercentLowAverage: round(average * spread * 0.76, 1),
    zerodotOnePercentLowIntegral: round(average * spread * 0.8, 1),
    min: round(average * spread * 0.5, 1),
    animationErrorP99: round((1000 / average) * 0.18, 1),
    animationErrorAverage: round((1000 / average) * 0.06, 1),
    adaptiveStd: round(average * 0.08, 1),
    cpuFpsPerTenWatts: cpuPower ? round((average / cpuPower) * 10, 2) : null,
    gpuFpsPerTenWatts: gpuPower ? round((average / gpuPower) * 10, 2) : null,
    appLatency: round(20 + (1000 / average) * 1.5, 1),
    gpuBusyAverage: round((1000 / average) * 0.85, 1),
    gpuBusyDeviation: 15,
    cpuMaxThreadLoad: sensors ? 70 + (index % 25) : null,
    cpuPower,
    cpuClock: sensors ? 5400 + ((index * 17) % 300) : null,
    cpuTemperature: sensors ? 60 + (index % 20) : null,
    gpuLoad: sensors ? 90 + (index % 9) : null,
    gpuPower,
    gpuTbpSim: null,
    gpuClock: sensors ? 2700 + ((index * 11) % 200) : null,
    gpuTemperature: sensors ? 62 + (index % 14) : null,
  };
}

/** 1.x's row of averages: every number column, to one place, none where a row has no value. */
export function averageOf(rows: Record<string, string | number | null>[]): Record<string, number | null> | null {
  if (rows.length < 2) {
    return null;
  }

  const average: Record<string, number | null> = {};

  for (const entry of COLUMNS.filter((candidate) => candidate.kind === 'number')) {
    const values = rows.map((row) => row[entry.key]);

    average[entry.key] = values.every((value) => typeof value === 'number')
      ? round((values as number[]).reduce((sum, value) => sum + value, 0) / values.length, 1)
      : null;
  }

  return average;
}

/** Puts the report endpoint and the settings' report section in front of a page. */
export async function stubReport(page: Page, library: Library, options: ReportStubOptions = {}): Promise<ReportService> {
  const service: ReportService = {
    section: { columns: [...DEFAULT_COLUMNS], showAverageRow: false, usePmdValues: false, ...options.section },
    requests: [],
    patches: [],
    unreadable: new Set(),
    delay: 0,
  };

  const settings = () => ({
    analysis: {
      stutteringFactor: 2.5,
      stutteringThreshold: 25,
      movingAverageWindowSize: 500,
      intervalAverageWindowTime: 500,
      fpsValuesRoundingDigits: 1,
      outlierMethod: 'None',
      metrics: ['average', 'p95', 'onePercentLowAverage', 'zerodotOnePercentLowAverage'],
      lShapeMetric: 'frametimes',
    },
    paths: { captureDirectory: 'Documents/CapFrameX/Captures' },
    appearance: { theme: options.theme ?? 'dark', adaptToDesktop: true },
    import: { offered: true },
    report: service.section,
  });

  await page.route(
    (url) => url.pathname === '/api/settings',
    async (route) => {
      const request = route.request();

      if (request.method() === 'PATCH') {
        const patch = (request.postDataJSON() as { report?: Record<string, unknown> }).report ?? {};

        service.patches.push(patch);

        if (patch['resetColumns']) {
          service.section.columns = [...DEFAULT_COLUMNS];
        }

        if (Array.isArray(patch['columns'])) {
          service.section.columns = [...(patch['columns'] as string[])];
        }

        if (typeof patch['showAverageRow'] === 'boolean') {
          service.section.showAverageRow = patch['showAverageRow'];
        }

        if (typeof patch['usePmdValues'] === 'boolean') {
          service.section.usePmdValues = patch['usePmdValues'];
        }
      }

      await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(settings()) });
    },
  );

  await page.route(
    (url) => url.pathname === '/api/report',
    async (route) => {
      const request = route.request().postDataJSON() as { ids: string[]; usePmdValues?: boolean };

      service.requests.push(request);

      const rows = request.ids.map((id) => {
        const index = library.records.findIndex((candidate) => candidate.id === id);
        const record = library.records[index];

        if (!record) {
          return { id, values: {}, error: `No record with id '${id}' is indexed.` };
        }

        const values = rowValues(record, index, request.usePmdValues);

        if (service.unreadable.has(id)) {
          const { game, date, time, cpu, gpu, comment } = values;

          return { id, values: { game, date, time, cpu, gpu, comment }, error: 'The capture could not be read.' };
        }

        return { id, values };
      });

      if (service.delay > 0) {
        await new Promise((resolve) => setTimeout(resolve, service.delay));
      }

      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          columns: COLUMNS,
          rows,
          average: averageOf(rows.filter((row) => !row.error).map((row) => row.values as Record<string, string | number | null>)),
        }),
      });
    },
  );

  return service;
}
