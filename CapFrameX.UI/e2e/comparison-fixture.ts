import { Page, Route } from '@playwright/test';

import { StubOptions, stubService } from './stub-service';

/**
 * A service for the comparison view, answering from generated captures.
 *
 * Laid over `stubService`: the stub answers the shell, this answers the record list, each record's
 * detail, analysis and frames, the metric catalogue and the saved comparison sets. The numbers are
 * computed from the frames it generates, so a range really changes them; they are not the
 * service's statistics and are not meant to be - those are tested in the service.
 *
 * Every request is kept in `requests`, and the sets live in `sets`, so a test can say what was asked
 * and what was saved.
 */

export interface FixtureRecord {
  readonly id: string;
  readonly game: string;
  readonly comment: string | null;
  readonly fps: number;
  readonly seconds: number;
  readonly processor: string;
  readonly gpu: string;
  readonly ram: string;
  readonly driver: string;
  readonly api: string;
  readonly createdAt: string;
}

interface Frames {
  readonly time: Float64Array;
  readonly frametimes: Float64Array;
}

export interface StoredSet {
  id: string;
  name: string;
  description: string | null;
  createdAt: string;
  updatedAt: string;
  revision: number;
  options: Record<string, unknown>;
  items: { recordId: string; label: string | null; caption: string | null }[];
}

export interface ComparisonFixture {
  readonly records: FixtureRecord[];
  readonly requests: URL[];
  readonly sets: StoredSet[];

  /** Records the service no longer has, as if their captures had been deleted. */
  readonly gone: Set<string>;
}

export interface FixtureOptions extends StubOptions {
  /** Frames per record instead of the frame rate times the duration, for the chart gate. */
  readonly framesPerRecord?: number;

  /** A record the service answers without variances, as for a capture of a single frame. */
  readonly withoutVariances?: string;

  /** Whether the captures know when the display showed their frames: every other one, for twice as long. */
  readonly displayTimes?: boolean;

  /** With those, the one record without them. */
  readonly withoutDisplayTimes?: string;

  /** How many records, of the list below and then more of the same. */
  readonly count?: number;

  /** Sets that exist before the page opens. */
  readonly sets?: StoredSet[];

  /** How long the frames of a record take to arrive, in milliseconds. */
  readonly seriesDelayMs?: number;
}

/** The captures of the mockup: a Core Ultra 9 285K with its cores switched off one way and another. */
const CAPTURES: readonly (readonly [string, string | null, number])[] = [
  ['Cyberpunk 2077', '8P + 16E', 104.8],
  ['Cyberpunk 2077', '8P + 8E', 103.1],
  ['Cyberpunk 2077', '8P + 0E', 97.1],
  ['Cyberpunk 2077', '6P + 0E', 77.1],
  ['Cyberpunk 2077', '5.5 GHz · 6 + 8', 101.4],
  ['Cyberpunk 2077', 'Default cores', 104.2],
  ['Cyberpunk 2077', '200 MHz offset', 105.9],
  ['Doom: The Dark Ages', null, 211.4],
  ['Counter-Strike 2', 'Dust II', 512.0],
  ['S.T.A.L.K.E.R. 2', null, 87.1],
];

const CATALOG = [
  ['max', 'Max', 'Max', 'Maximum'],
  ['p99', 'P99', 'P99', '99% percentile'],
  ['p95', 'P95', 'P95', '95% percentile'],
  ['average', 'Avg', 'Average', 'Average'],
  ['median', 'Med', 'Median', 'Median'],
  ['p5', 'P5', 'P5', '5% percentile'],
  ['p1', 'P1', 'P1', '1% percentile'],
  ['p0dot2', 'P0.2', 'P0.2', '0.2% percentile'],
  ['p0dot1', 'P0.1', 'P0.1', '0.1% percentile'],
  ['onePercentLowAverage', '1% Low Avg', '1% low', '1% low average'],
  ['zerodotTwoPercentLowAverage', '0.2% Low Avg', '0.2% low', '0.2% low average'],
  ['zerodotOnePercentLowAverage', '0.1% Low Avg', '0.1% low', '0.1% low average'],
  ['min', 'Min', 'Min', 'Minimum'],
  ['adaptiveStd', 'Adp STDEV', 'Adaptive std. dev.', 'Adaptive STDEV'],
  ['gpuActiveAverage', 'GPU Avg', 'GPU busy average', 'GPU Active Average'],
] as const;

function noise(seed: number): () => number {
  let state = seed >>> 0;

  return () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;

    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function framesOf(record: FixtureRecord, index: number, count: number): Frames {
  const random = noise(index * 7919 + 17);
  const base = 1000 / record.fps;
  const time = new Float64Array(count);
  const frametimes = new Float64Array(count);
  let elapsed = 0;
  let wander = 0;

  for (let at = 0; at < count; at++) {
    wander = (wander + (random() - 0.5) * base * 0.06) * 0.97;
    const spike = at % 997 === 500 ? base * (2 + (index % 3)) : 0;
    const frame = Math.max(base * 0.4, base + wander + (random() - 0.5) * base * 0.25 + spike);

    time[at] = elapsed / 1000;
    frametimes[at] = frame;
    elapsed += frame;
  }

  return { time, frametimes };
}

function quantile(sorted: Float64Array, q: number): number {
  if (sorted.length === 0) {
    return NaN;
  }

  const at = Math.min(sorted.length - 1, Math.max(0, Math.round(q * (sorted.length - 1))));

  return sorted[at];
}

function mean(values: ArrayLike<number>): number {
  let sum = 0;

  for (let at = 0; at < values.length; at++) {
    sum += values[at];
  }

  return values.length === 0 ? NaN : sum / values.length;
}

/** Rough frame-rate statistics of a window: what the view shows, not what the service computes. */
function metricsOf(window: Float64Array): Record<string, number> {
  const sorted = Float64Array.from(window).sort();
  const slowest = (share: number) => sorted.subarray(Math.max(0, Math.floor(sorted.length * (1 - share))));
  const fps = (ms: number) => 1000 / ms;

  return {
    max: fps(sorted[0]),
    p99: fps(quantile(sorted, 0.01)),
    p95: fps(quantile(sorted, 0.05)),
    average: fps(mean(sorted)),
    median: fps(quantile(sorted, 0.5)),
    p5: fps(quantile(sorted, 0.95)),
    p1: fps(quantile(sorted, 0.99)),
    p0dot2: fps(quantile(sorted, 0.998)),
    p0dot1: fps(quantile(sorted, 0.999)),
    onePercentLowAverage: fps(mean(slowest(0.01))),
    zerodotTwoPercentLowAverage: fps(mean(slowest(0.002))),
    zerodotOnePercentLowAverage: fps(mean(slowest(0.001))),
    min: fps(sorted[sorted.length - 1]),
    adaptiveStd: 0.6,
    gpuActiveAverage: fps(mean(sorted)) * 1.4,
  };
}

/** The differences from frame to frame, in the service's five groups. */
function variancesOf(window: Float64Array): { fromMs: number; toMs: number | null; percent: number }[] {
  const limits = [0, 2, 4, 8, 12];
  const counts = limits.map(() => 0);

  for (let at = 1; at < window.length; at++) {
    const difference = Math.abs(window[at] - window[at - 1]);

    counts[limits.findLastIndex((limit) => difference >= limit)]++;
  }

  return limits.map((fromMs, at) => ({
    fromMs,
    toMs: limits[at + 1] ?? null,
    percent: Math.round((counts[at] / (window.length - 1)) * 10_000) / 100,
  }));
}

function summaryOf(record: FixtureRecord, frames: Frames, sparkline: number[]) {
  const count = frames.frametimes.length;

  return {
    id: record.id,
    name: `${record.game.replace(/[^A-Za-z0-9]+/g, '')}-${record.id}.json`,
    gameName: record.game,
    processName: null,
    createdAt: record.createdAt,
    durationSeconds: count === 0 ? 0 : frames.time[count - 1],
    runCount: 1,
    frameCount: count,
    sparkline,
    processor: record.processor,
    gpu: record.gpu,
    hasPcLatency: false,
    hasDisplayChange: false,
    averageFps: record.fps,
    p1Fps: record.fps * 0.74,
    p99Fps: record.fps * 1.2,
    comment: record.comment,
  };
}

/** Puts the comparison's service in front of a page. Call before the first navigation. */
export async function comparisonService(page: Page, options: FixtureOptions = {}): Promise<ComparisonFixture> {
  await stubService(page, options);

  const count = options.count ?? CAPTURES.length;
  const records: FixtureRecord[] = Array.from({ length: count }, (_, index) => {
    const [game, comment, fps] = CAPTURES[index % CAPTURES.length];

    return {
      id: `cmp-${index + 1}`,
      game,
      comment: index < CAPTURES.length ? comment : `${comment ?? 'Run'} #${index + 1}`,
      fps,
      seconds: 60,
      processor: 'Core Ultra 9 285K',
      gpu: index === 7 ? 'GeForce RTX 5090' : 'Radeon RX 7900 XTX',
      ram: '48 GB DDR5-8200',
      driver: index % 2 === 0 ? '25.11.1' : '25.10.2',
      api: index === 8 ? 'D3D11' : 'D3D12',
      // Fixed dates, well away from today, in the order of the mockup's list.
      createdAt: new Date(Date.UTC(2026, 9, 26 + Math.floor(index / 2), 18 + (index % 3), 18 + index)).toISOString(),
    };
  });

  const frames = new Map<string, Frames>();
  const framesFor = (record: FixtureRecord) => {
    let found = frames.get(record.id);

    if (!found) {
      const index = records.indexOf(record);
      found = framesOf(record, index, options.framesPerRecord ?? Math.round(record.fps * record.seconds));
      frames.set(record.id, found);
    }

    return found;
  };

  const sparklineOf = (record: FixtureRecord) => {
    const all = framesFor(record).frametimes;
    const step = Math.max(1, Math.floor(all.length / 64));

    return Array.from({ length: 64 }, (_, at) => all[Math.min(all.length - 1, at * step)]);
  };

  const fixture: ComparisonFixture = { records, requests: [], sets: options.sets ?? [], gone: new Set() };
  let nextSet = fixture.sets.length + 1;

  const json = (route: Route, body: unknown, status = 200) =>
    route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });

  const problem = (route: Route, status: number, title: string, detail?: string) =>
    route.fulfill({ status, contentType: 'application/problem+json', body: JSON.stringify({ title, detail, status }) });

  const find = (id: string) => (fixture.gone.has(id) ? undefined : records.find((record) => record.id === id));

  const hasDisplayTimes = (id: string) => options.displayTimes === true && id !== options.withoutDisplayTimes;

  /** What the display showed of a record: null for a frame it never did. */
  const shownOf = (frametimes: Float64Array) => Array.from(frametimes, (frametime, at) => (at % 2 === 0 ? null : frametime * 2));

  const summaryFor = (record: FixtureRecord) => summaryOf(record, framesFor(record), sparklineOf(record));

  const setDetail = (set: StoredSet) => ({
    id: set.id,
    name: set.name,
    description: set.description,
    createdAt: set.createdAt,
    updatedAt: set.updatedAt,
    revision: set.revision,
    options: set.options,
    items: set.items.map((item, position) => {
      const record = find(item.recordId);

      return {
        recordId: item.recordId,
        position,
        label: item.label,
        caption: item.caption,
        record: record ? summaryFor(record) : null,
      };
    }),
  });

  const setSummary = (set: StoredSet) => ({
    id: set.id,
    name: set.name,
    description: set.description,
    recordCount: set.items.length,
    missingCount: set.items.filter((item) => !find(item.recordId)).length,
    createdAt: set.createdAt,
    updatedAt: set.updatedAt,
    revision: set.revision,
  });

  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const method = request.method();

    fixture.requests.push(url);

    if (path === '/api/analysis/metrics') {
      return json(
        route,
        CATALOG.map(([key, label, name, description]) => ({
          key,
          label,
          name,
          description,
          source: key.startsWith('gpuActive') ? 'gpuActive' : 'frametimes',
        })),
      );
    }

    if (path === '/api/records') {
      const listed = records.filter((record) => !fixture.gone.has(record.id)).map(summaryFor);

      return json(route, { records: listed, total: listed.length });
    }

    if (path === '/api/comparisons' && method === 'GET') {
      return json(route, [...fixture.sets].sort((a, b) => a.name.localeCompare(b.name)).map(setSummary));
    }

    if (path === '/api/comparisons' && method === 'POST') {
      const body = request.postDataJSON() as Partial<StoredSet> & { items: StoredSet['items'] };

      if (fixture.sets.some((set) => set.name.toLowerCase() === body.name?.trim().toLowerCase())) {
        return problem(route, 409, 'A set of that name exists.', `"${body.name}" is taken; choose another name.`);
      }

      const now = new Date(Date.UTC(2026, 11, 8, 12, nextSet)).toISOString();
      const set: StoredSet = {
        id: `set-${nextSet++}`,
        name: body.name!.trim(),
        description: body.description ?? null,
        createdAt: now,
        updatedAt: now,
        revision: 1,
        options: body.options ?? {},
        items: body.items.map((item) => ({ recordId: item.recordId, label: item.label ?? null, caption: item.caption ?? null })),
      };

      fixture.sets.push(set);

      return json(route, setDetail(set), 201);
    }

    const setMatch = /^\/api\/comparisons\/([^/]+)(\/duplicate)?$/.exec(path);

    if (setMatch) {
      const set = fixture.sets.find((candidate) => candidate.id === setMatch[1]);

      if (!set) {
        return problem(route, 404, 'Comparison set not found.');
      }

      if (setMatch[2] && method === 'POST') {
        const body = request.postDataJSON() as { name: string };
        const now = new Date(Date.UTC(2026, 11, 8, 13, nextSet)).toISOString();
        const copy: StoredSet = { ...structuredClone(set), id: `set-${nextSet++}`, name: body.name, createdAt: now, updatedAt: now, revision: 1 };

        fixture.sets.push(copy);

        return json(route, setDetail(copy), 201);
      }

      if (method === 'GET') {
        return json(route, setDetail(set));
      }

      if (method === 'DELETE') {
        fixture.sets.splice(fixture.sets.indexOf(set), 1);

        return route.fulfill({ status: 204, body: '' });
      }

      if (method === 'PUT' || method === 'PATCH') {
        const body = request.postDataJSON() as Partial<StoredSet> & { expectedRevision?: number };

        if (body.expectedRevision !== undefined && body.expectedRevision !== set.revision) {
          return problem(route, 409, 'The set changed meanwhile.', 'Open it again to see what changed.');
        }

        if (
          body.name !== undefined &&
          fixture.sets.some((other) => other !== set && other.name.toLowerCase() === body.name!.trim().toLowerCase())
        ) {
          return problem(route, 409, 'A set of that name exists.', `"${body.name}" is taken; choose another name.`);
        }

        set.name = body.name?.trim() ?? set.name;
        set.description = body.description === undefined ? set.description : body.description;
        set.options = body.options ?? set.options;
        set.items = body.items
          ? body.items.map((item) => ({ recordId: item.recordId, label: item.label ?? null, caption: item.caption ?? null }))
          : set.items;
        set.revision++;
        set.updatedAt = new Date(Date.UTC(2026, 11, 8, 14, set.revision)).toISOString();

        return json(route, setDetail(set));
      }
    }

    const recordMatch = /^\/api\/records\/([^/]+)(\/analysis|\/series)?$/.exec(path);

    if (recordMatch) {
      const record = find(decodeURIComponent(recordMatch[1]));

      if (!record) {
        return problem(route, 404, 'Record not found.');
      }

      const all = framesFor(record);

      if (!recordMatch[2]) {
        return json(route, {
          summary: summaryFor(record),
          info: {
            gameName: record.game,
            comment: record.comment,
            processor: record.processor,
            gpu: record.gpu,
            systemRam: record.ram,
            gpuDriverVersion: record.driver,
            apiInfo: record.api,
          },
          runs: [{ index: 0, durationSeconds: record.seconds, frameCount: all.frametimes.length, hasPcLatency: false, hasDisplayChange: hasDisplayTimes(record.id), hasGpuActive: true }],
          chips: [],
          source: { filePath: null, fileSize: null, modifiedUtc: null, indexVersion: 2 },
        });
      }

      const start = Number(url.searchParams.get('start') ?? 0);
      const endParam = url.searchParams.get('end');
      const last = all.time[all.time.length - 1] ?? 0;
      const end = endParam === null ? last : Math.max(start, Number(endParam));
      const from = all.time.findIndex((time) => time >= start);
      let to = all.time.findIndex((time) => time > end);

      to = to < 0 ? all.time.length : to;

      const presented = from < 0 ? new Float64Array(0) : all.frametimes.subarray(from, to);
      const window =
        url.searchParams.get('samples') === 'displaychange'
          ? Float64Array.from(hasDisplayTimes(record.id) ? shownOf(presented).filter((time) => time !== null) : [])
          : presented;

      if (recordMatch[2] === '/series') {
        if (options.seriesDelayMs) {
          await new Promise((resolve) => setTimeout(resolve, options.seriesDelayMs));
        }

        return json(route, {
          time: Array.from(all.time),
          frametimes: url.searchParams.get('kinds') === 'frametimes' ? Array.from(all.frametimes) : null,
          fps: null,
          displayChange: url.searchParams.get('kinds') === 'displaychange' ? shownOf(all.frametimes) : null,
          pcLatency: null,
          window: { startSeconds: 0, endSeconds: last, frameCount: all.time.length, run: null },
        });
      }

      const values = { ...metricsOf(window), average: metricsOf(presented)['average'] };
      const wanted = (url.searchParams.get('metrics') ?? 'average,p95,onePercentLowAverage,zerodotOnePercentLowAverage,adaptiveStd').split(',');
      const sorted = Float64Array.from(window).sort();
      const averageMs = mean(window);
      const stutter = window.filter((frame) => frame > averageMs * 2.5);
      const stutterSeconds = mean(stutter) * stutter.length;
      const totalSeconds = mean(window) * window.length;

      return json(route, {
        metrics: wanted.map((key) => {
          const entry = CATALOG.find((candidate) => candidate[0] === key)!;

          return { key, label: entry[1], name: entry[2], value: window.length === 0 ? null : values[key], unit: 'fps' };
        }),
        framePacing: {
          smoothPercent: 100 - (stutter.length === 0 ? 0 : (stutterSeconds / totalSeconds) * 100),
          stutterPercent: stutter.length === 0 ? 0 : (stutterSeconds / totalSeconds) * 100,
          lowFpsPercent: 0,
          spikeCount: stutter.length,
          worstSpike: null,
        },
        pcLatency: null,
        lShape: Array.from({ length: 50 }, (_, at) => {
          const q = at < 40 ? at * 2.4 : 96 + (at - 40) * 0.39;

          return { x: q, y: quantile(sorted, q / 100) };
        }),
        distribution: Array.from({ length: 30 }, (_, at) => {
          const centre = sorted.length === 0 ? 0 : quantile(sorted, 0.5) * (0.7 + at * 0.02);

          return { x: centre, y: Math.max(0, 12 * Math.exp(-((at - 14) ** 2) / 18)) };
        }),
        variances: window.length < 2 || record.id === options.withoutVariances ? null : variancesOf(window),
        window: { startSeconds: start, endSeconds: end, frameCount: presented.length, run: null },
        thresholds: { stutteringFactor: 2.5, stutteringThreshold: 25, outlierMethod: 'None' },
      });
    }

    return route.fallback();
  });

  return fixture;
}
