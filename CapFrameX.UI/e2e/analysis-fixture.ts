import { Page, Route } from '@playwright/test';

import { StubOptions, stubService } from './stub-service';

/**
 * A service for the analysis view, answering from generated captures.
 *
 * Laid over `stubService`: the stub answers the shell (health, events, the record list's looks),
 * and this answers what the analysis asks - a record with three runs, the analysis of any window
 * and the series behind the chart. Its numbers are computed from the frames it generates, so a
 * narrower range or another run really changes them, which is what the tests check; they are not
 * the service's statistics and are not meant to be.
 *
 * Every analysis and series request is kept in `requests`, so a test can say what was asked.
 */
export interface AnalysisFixture {
  readonly requests: URL[];
  readonly settings: { analysis: { metrics: string[] } & Record<string, unknown> } & Record<string, unknown>;
}

interface FakeRun {
  readonly time: number[];
  readonly frametimes: number[];
  readonly displayChange: (number | null)[] | null;
  readonly pcLatency: (number | null)[] | null;
}

interface FakeRecord {
  readonly id: string;
  readonly game: string;
  readonly runs: FakeRun[];
  readonly chips: { key: string; label: string }[];
}

/** 1.x's abbreviations, as the service's `label` carries them. */
const LABELS: Record<string, string> = {
  max: 'Max',
  p99: 'P99',
  p95: 'P95',
  average: 'Avg',
  median: 'Med',
  p5: 'P5',
  p1: 'P1',
  p0dot2: 'P0.2',
  p0dot1: 'P0.1',
  onePercentLowAverage: '1% Low Avg',
  zerodotTwoPercentLowAverage: '0.2% Low Avg',
  zerodotOnePercentLowAverage: '0.1% Low Avg',
  min: 'Min',
  adaptiveStd: 'Adp STDEV',
  gpuActiveAverage: 'GPU Avg',
};

/** What a tile calls them, as the service's `name` carries it. */
const NAMES: Record<string, string> = {
  max: 'Max',
  p99: 'P99',
  p95: 'P95',
  average: 'Average',
  median: 'Median',
  p5: 'P5',
  p1: 'P1',
  p0dot2: 'P0.2',
  p0dot1: 'P0.1',
  onePercentLowAverage: '1% low',
  zerodotTwoPercentLowAverage: '0.2% low',
  zerodotOnePercentLowAverage: '0.1% low',
  min: 'Min',
  adaptiveStd: 'Adaptive std. dev.',
  gpuActiveAverage: 'GPU busy average',
};

const MS_LABELS: Record<string, string> = {
  max: 'Min',
  p99: 'P1',
  p95: 'P5',
  average: 'Average',
  median: 'Median',
  p5: 'P95',
  p1: 'P99',
  p0dot2: 'P99.8',
  p0dot1: 'P99.9',
  onePercentLowAverage: '1% High Average',
  zerodotTwoPercentLowAverage: '0.2% High Average',
  zerodotOnePercentLowAverage: '0.1% High Average',
  min: 'Max',
  adaptiveStd: 'Adaptive STDEV',
  gpuActiveAverage: 'GPU-Busy Average',
};

const PERCENTILES = [
  'p99',
  'p95',
  'median',
  'average',
  'p5',
  'p1',
  'onePercentLowAverage',
  'p0dot2',
  'p0dot1',
  'zerodotOnePercentLowAverage',
];

function noise(seed: number): () => number {
  let state = seed >>> 0;

  return () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;

    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** One run: frames of about `base` ms, starting at `startSeconds`, with a spike in the middle. */
function run(seed: number, count: number, base: number, startSeconds: number, extras: boolean): FakeRun {
  const random = noise(seed);
  const frametimes: number[] = [];
  const time: number[] = [];
  let elapsed = startSeconds;
  let wander = 0;

  for (let index = 0; index < count; index++) {
    wander = (wander + (random() - 0.5) * 0.7) * 0.97;
    const frame = Math.max(base * 0.4, base + wander + (random() - 0.5) * 2);

    frametimes.push(index === Math.floor(count * 0.55) ? base * 3.6 : frame);
    time.push(elapsed);
    elapsed += frametimes[index] / 1000;
  }

  return {
    time,
    frametimes,
    displayChange: extras ? frametimes.map((frame, index) => (index % 37 === 5 ? null : Math.round(frame / 4.167) * 4.167 || 4.167)) : null,
    pcLatency: extras ? frametimes.map((frame) => frame * 3.4 + 8) : null,
  };
}

function chain(...runs: ((start: number) => FakeRun)[]): FakeRun[] {
  const result: FakeRun[] = [];
  let start = 0;

  for (const make of runs) {
    const made = make(start);

    result.push(made);
    start = made.time[made.time.length - 1] + made.frametimes[made.frametimes.length - 1] / 1000;
  }

  return result;
}

const RECORDS: FakeRecord[] = [
  {
    id: 'record-1',
    game: 'Cyberpunk 2077',
    runs: chain(
      (start) => run(11, 2400, 7, start, true),
      (start) => run(12, 2300, 7.4, start, true),
      (start) => run(13, 2500, 6.8, start, true),
    ),
    chips: [
      { key: 'cpu', label: 'Core Ultra 9 285K' },
      { key: 'gpu', label: 'GeForce RTX 5090' },
      { key: 'ram', label: '32 GB DDR5-6400' },
      { key: 'api', label: 'D3D12' },
      { key: 'resolution', label: '3840 x 2160' },
      { key: 'presentation', label: 'Hardware: Independent Flip' },
      { key: 'driver', label: 'Driver 591.44' },
      { key: 'features', label: 'ReBAR · HAGS · Game Mode' },
    ],
  },
  {
    id: 'record-2',
    game: 'Cyberpunk 2077',
    runs: chain((start) => run(21, 3000, 8.5, start, false)),
    chips: [
      { key: 'cpu', label: 'Core Ultra 9 285K' },
      { key: 'gpu', label: 'GeForce RTX 5090' },
    ],
  },
];

function quantile(sorted: number[], p: number): number {
  if (sorted.length === 0) {
    return NaN;
  }

  const position = (sorted.length - 1) * p;
  const low = Math.floor(position);
  const high = Math.ceil(position);

  return sorted[low] + (sorted[high] - sorted[low]) * (position - low);
}

function round(value: number, digits = 1): number {
  const factor = 10 ** digits;

  return Math.round(value * factor) / factor;
}

/** Frame rate and frame time of one metric, computed plainly from the frames. */
function metric(key: string, frames: number[]): { value: number | null; ms: number | null } {
  if (frames.length === 0) {
    return { value: null, ms: null };
  }

  const sorted = [...frames].sort((a, b) => a - b);
  const fps = frames.map((frame) => 1000 / frame).sort((a, b) => a - b);
  const sum = frames.reduce((total, frame) => total + frame, 0);
  const highAverage = (share: number) => {
    const slow = sorted.slice(Math.floor(sorted.length * (1 - share)));

    return slow.reduce((total, frame) => total + frame, 0) / slow.length;
  };

  switch (key) {
    case 'average':
      return { value: (frames.length * 1000) / sum, ms: sum / frames.length };
    case 'max':
      return { value: fps[fps.length - 1], ms: sorted[0] };
    case 'min':
      return { value: fps[0], ms: sorted[sorted.length - 1] };
    case 'median':
      return { value: quantile(fps, 0.5), ms: quantile(sorted, 0.5) };
    case 'onePercentLowAverage':
      return { value: 1000 / highAverage(0.01), ms: highAverage(0.01) };
    case 'zerodotTwoPercentLowAverage':
      return { value: 1000 / highAverage(0.002), ms: highAverage(0.002) };
    case 'zerodotOnePercentLowAverage':
      return { value: 1000 / highAverage(0.001), ms: highAverage(0.001) };
    case 'adaptiveStd': {
      const mean = sum / frames.length;
      const deviation = Math.sqrt(frames.reduce((total, frame) => total + (frame - mean) ** 2, 0) / frames.length);

      return { value: (1000 / mean ** 2) * deviation, ms: deviation };
    }
    case 'gpuActiveAverage':
      return { value: null, ms: null };
    default: {
      const percent = Number(key.replace('p', '').replace('dot', '.')) / 100;

      return { value: quantile(fps, percent), ms: quantile(sorted, 1 - percent) };
    }
  }
}

function describe(key: string, frames: number[]) {
  const { value, ms } = metric(key, frames);

  return {
    key,
    label: LABELS[key] ?? key,
    value: value === null ? null : round(value),
    unit: 'fps',
    milliseconds: ms === null ? null : round(ms, 1),
    millisecondsLabel: MS_LABELS[key] ?? key,
    name: NAMES[key] ?? key,
  };
}

function selected(record: FakeRecord, runIndex: number | null): FakeRun[] {
  return runIndex === null ? record.runs : [record.runs[runIndex]];
}

function window(runs: FakeRun[], start: number | null, end: number | null) {
  const frames: number[] = [];
  const times: number[] = [];

  for (const item of runs) {
    item.time.forEach((time, index) => {
      if ((start === null || time >= start) && (end === null || time <= end)) {
        frames.push(item.frametimes[index]);
        times.push(time);
      }
    });
  }

  return { frames, times };
}

function summary(record: FakeRecord, index: number) {
  const frames = record.runs.reduce((total, item) => total + item.frametimes.length, 0);
  const last = record.runs[record.runs.length - 1];
  const duration = last.time[last.time.length - 1];
  const average = metric('average', record.runs.flatMap((item) => item.frametimes)).value!;

  return {
    id: record.id,
    name: record.game,
    gameName: record.game,
    processName: null,
    createdAt: new Date(Date.UTC(2026, 10, 20 - index, 16, 10)).toISOString(),
    durationSeconds: duration,
    runCount: record.runs.length,
    frameCount: frames,
    sparkline: record.runs[0].frametimes.slice(0, 64),
    processor: 'Core Ultra 9 285K',
    gpu: 'GeForce RTX 5090',
    hasPcLatency: record.runs[0].pcLatency !== null,
    hasDisplayChange: record.runs[0].displayChange !== null,
    averageFps: round(average),
    p1Fps: round(average * 0.7),
    p99Fps: round(average * 1.25),
  };
}

function numberParam(url: URL, name: string): number | null {
  const value = url.searchParams.get(name);

  return value === null || value === '' ? null : Number(value);
}

/** Puts the fake in front of a page. Call before the first navigation. */
export async function analysisService(page: Page, options: StubOptions = {}): Promise<AnalysisFixture> {
  await stubService(page, options);

  const fixture: AnalysisFixture = {
    requests: [],
    settings: {
      analysis: {
        stutteringFactor: 2.5,
        stutteringThreshold: 25,
        movingAverageWindowSize: 500,
        intervalAverageWindowTime: 500,
        fpsValuesRoundingDigits: 1,
        outlierMethod: 'None',
        metrics: ['average', 'p95', 'onePercentLowAverage', 'zerodotOnePercentLowAverage', 'adaptiveStd'],
        lShapeMetric: 'frametimes',
      },
      paths: { captureDirectory: 'Documents/CapFrameX/Captures' },
      appearance: { theme: options.theme ?? 'dark', adaptToDesktop: options.adaptToDesktop ?? true },
      import: { offered: true },
    },
  };

  const json = (route: Route, body: unknown, status = 200) =>
    route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });

  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;

    if (path === '/api/settings') {
      if (request.method() === 'PATCH') {
        const patch = request.postDataJSON() as { analysis?: Record<string, unknown>; appearance?: Record<string, unknown> };

        Object.assign(fixture.settings.analysis, patch.analysis ?? {});
        Object.assign(fixture.settings['appearance'] as object, patch.appearance ?? {});
      }

      return json(route, fixture.settings);
    }

    if (path === '/api/analysis/metrics') {
      return json(
        route,
        Object.keys(LABELS).map((key) => ({
          key,
          label: LABELS[key],
          name: NAMES[key],
          description: `${NAMES[key]}, spelled out`,
          source: key.startsWith('gpu') ? 'gpuActive' : 'frametimes',
        })),
      );
    }

    if (path === '/api/records') {
      return json(route, { records: RECORDS.map(summary), total: RECORDS.length });
    }

    const match = /^\/api\/records\/([^/]+)(\/analysis|\/series)?$/.exec(path);
    const record = match ? RECORDS.find((candidate) => candidate.id === match[1]) : undefined;

    if (!match || !record) {
      return route.fallback();
    }

    if (!match[2]) {
      return json(route, {
        summary: summary(record, RECORDS.indexOf(record)),
        info: { gameName: record.game, processor: 'Core Ultra 9 285K', gpu: 'GeForce RTX 5090' },
        runs: record.runs.map((item, index) => ({
          index,
          durationSeconds: item.time[item.time.length - 1] - item.time[0],
          frameCount: item.frametimes.length,
          presentMonRuntime: 'DXGI',
          hasPcLatency: item.pcLatency !== null,
          hasDisplayChange: item.displayChange !== null,
          hasGpuActive: false,
        })),
        chips: record.chips,
        source: { filePath: null, fileSize: null, modifiedUtc: null, indexVersion: 2 },
      });
    }

    fixture.requests.push(url);

    const runIndex = numberParam(url, 'run');

    if (runIndex !== null && (runIndex < 0 || runIndex >= record.runs.length)) {
      return json(route, { title: 'The request could not be read.', detail: `The capture has ${record.runs.length} run(s).` }, 400);
    }

    const runs = selected(record, runIndex);

    if (match[2] === '/series') {
      const kinds = (url.searchParams.get('kinds') ?? 'frametimes').split(',');
      const { frames, times } = window(runs, null, null);
      const column = (pick: (item: FakeRun) => (number | null)[] | null) => {
        const values = runs.flatMap((item) => pick(item) ?? []);

        return values.length > 0 ? values : null;
      };
      const average = frames.map((_, index, all) => {
        const from = Math.max(0, index - 25);
        const slice = all.slice(from, index + 1);

        return slice.reduce((total, frame) => total + frame, 0) / slice.length;
      });

      return json(route, {
        time: times,
        frametimes: kinds.includes('frametimes') ? frames : null,
        fps: kinds.includes('fps') ? frames.map((frame) => 1000 / frame) : null,
        displayChange: kinds.includes('displaychange') ? column((item) => item.displayChange) : null,
        pcLatency: kinds.includes('pclatency') ? column((item) => item.pcLatency) : null,
        movingAverage: kinds.includes('movingaverage') ? average : null,
        inputLag: kinds.includes('inputlag') && runs[0].displayChange ? frames.map((frame) => frame * 2.1 + 4) : null,
        inputLagLowerBound: kinds.includes('inputlag') && runs[0].displayChange ? frames.map((frame) => frame + 4) : null,
        inputLagUpperBound: kinds.includes('inputlag') && runs[0].displayChange ? frames.map((frame) => frame * 3.2 + 4) : null,
        window: { startSeconds: times[0], endSeconds: times[times.length - 1], frameCount: frames.length, run: runIndex },
      });
    }

    const start = numberParam(url, 'start');
    const end = numberParam(url, 'end');
    const { frames, times } = window(runs, start, end);
    const keys = (url.searchParams.get('metrics') ?? fixture.settings.analysis.metrics.join(',')).split(',');
    const total = frames.reduce((sum, frame) => sum + frame, 0) / 1000;
    const worst = frames.reduce((best, frame, index) => (frame > frames[best] ? index : best), 0);
    const latency = runs[0].pcLatency ? frames.map((frame) => frame * 3.4 + 8) : null;

    return json(route, {
      metrics: keys.map((key) => describe(key, frames)),
      percentiles: PERCENTILES.map((key) => describe(key, frames)),
      framePacing: {
        smoothPercent: 98.6,
        stutterPercent: 1.0,
        lowFpsPercent: 0.4,
        spikeCount: 1,
        worstSpike: frames.length > 0 ? { timeSeconds: times[worst], milliseconds: frames[worst] } : null,
        smoothSeconds: round(total * 0.986, 3),
        stutterSeconds: round(total * 0.01, 3),
        lowFpsSeconds: round(total * 0.004, 3),
      },
      pcLatency: latency ? { averageMs: round(metric('average', latency).ms!, 2), p99Ms: round(quantile([...latency].sort((a, b) => a - b), 0.99), 2) } : null,
      timings: latency ? { gpuBusyMs: 6.4, animationErrorMs: 0.9 } : { gpuBusyMs: null, animationErrorMs: null },
      inputLag: runs[0].displayChange ? { expectedMs: 18.2, lowerBoundMs: 11.1, upperBoundMs: 25.3 } : null,
      lShape: [90, 95, 99, 99.9].map((x) => ({ x, y: quantile([...frames].sort((a, b) => a - b), x / 100) })),
      distribution: [5, 6, 7, 8, 9].map((x) => ({ x, y: 20 })),
      window: { startSeconds: start ?? 0, endSeconds: end ?? times[times.length - 1], frameCount: frames.length, run: runIndex },
      thresholds: { stutteringFactor: 2.5, stutteringThreshold: 25, outlierMethod: 'None', adaptiveStdWindowMs: 500 },
    });
  });

  return fixture;
}
