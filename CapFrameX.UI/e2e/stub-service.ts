import { Page } from '@playwright/test';

import { serviceAddress } from './service';

/**
 * A service that answers from this file.
 *
 * For tests that are a statement about the shell and its looks rather than about captures: they
 * have to run where no service does - a CI runner, a machine without administrator rights - and
 * their pictures have to be the same every time. Tests about real data keep using `service.ts`.
 *
 * The page is told to talk to its own origin, so the requests never leave the browser: Playwright
 * answers them before they reach the dev host.
 */

/** What the desktop host would report about the desktop, as `window.__CX__.desktop`. */
export interface DesktopReport {
  desktop?: string;
  titleBar?: string;
  accentColor?: string;
  windowButtons?: string[];
  windowButtonsSide?: string;
}

export interface StubOptions {
  desktop?: DesktopReport;
  theme?: 'system' | 'light' | 'dark';
  adaptToDesktop?: boolean;
}

const RECORDS = [
  ['Cyberpunk 2077', 142.3, 7.0, 2.0, 60],
  ['Cyberpunk 2077', 118.0, 8.5, 2.3, 60],
  ['Doom: The Dark Ages', 211.4, 4.7, 1.1, 30],
  ['Kingdom Come: Deliverance II', 96.2, 10.4, 2.5, 60],
  ['S.T.A.L.K.E.R. 2', 87.1, 11.5, 3.1, 60],
  ['Counter-Strike 2', 512.0, 1.95, 0.7, 20],
  ['Mafia: The Old Country', 104.4, 9.6, 2.0, 60],
  ['Crysis Remastered', 133.0, 7.5, 2.6, 45],
] as const;

/** The same numbers on every run: a picture that changes by itself cannot be compared. */
function noise(seed: number): () => number {
  let state = seed >>> 0;

  return () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;

    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function frametimes(seed: number, count: number, base: number, jitter: number): number[] {
  const random = noise(seed);
  const values: number[] = [];
  let wander = 0;

  for (let index = 0; index < count; index++) {
    wander = (wander + (random() - 0.5) * jitter * 0.35) * 0.97;
    values.push(Math.max(base * 0.3, base + wander + (random() - 0.5) * jitter));
  }

  values[Math.floor(count * 0.52)] = base * 3.8;

  return values;
}

function summary(index: number) {
  const [name, averageFps, base, jitter, seconds] = RECORDS[index];

  return {
    id: `record-${index + 1}`,
    name,
    gameName: name,
    processName: null,
    // Fixed dates, well away from "today", so no picture depends on when it was taken.
    createdAt: new Date(Date.UTC(2026, 10, 20 - index, 16, 10)).toISOString(),
    durationSeconds: seconds,
    runCount: 1,
    frameCount: Math.round(averageFps * seconds),
    sparkline: frametimes(index + 1, 64, base, jitter),
    processor: 'Core Ultra 9 285K',
    gpu: 'GeForce RTX 5090',
    hasPcLatency: true,
    hasDisplayChange: true,
    averageFps,
    p1Fps: averageFps * 0.7,
    p99Fps: averageFps * 1.25,
  };
}

function series() {
  const frames = frametimes(7, 1800, 7, 1.9);
  let elapsed = 0;
  const time = frames.map((frame) => (elapsed += frame / 1000));

  return {
    time,
    frametimes: frames,
    fps: frames.map((frame) => 1000 / frame),
    displayChange: null,
    pcLatency: null,
    window: { startSeconds: 0, endSeconds: elapsed, frameCount: frames.length, run: null },
  };
}

const ANALYSIS = {
  metrics: [
    { key: 'average', label: 'Average', value: 142.3, unit: 'fps' },
    { key: 'p95', label: 'P95', value: 181.6, unit: 'fps' },
    { key: 'onePercentLowAverage', label: '1% low', value: 98.4, unit: 'fps' },
    { key: 'zerodotOnePercentLowAverage', label: '0.1% low', value: 74.9, unit: 'fps' },
  ],
  framePacing: {
    smoothPercent: 98.6,
    stutterPercent: 1.0,
    lowFpsPercent: 0.4,
    spikeCount: 3,
    worstSpike: { timeSeconds: 6.5, milliseconds: 26.6 },
  },
  pcLatency: { averageMs: 32.6, p99Ms: 41.8 },
  lShape: [],
  distribution: [],
  window: { startSeconds: 0, endSeconds: 12.6, frameCount: 1800, run: null },
  thresholds: { stutteringFactor: 2.5, stutteringThreshold: 25, outlierMethod: 'None' },
};

const CHIPS = [
  { key: 'cpu', label: 'Core Ultra 9 285K' },
  { key: 'gpu', label: 'GeForce RTX 5090' },
  { key: 'ram', label: '32 GB DDR5-6400' },
  { key: 'resolution', label: '3840 x 2160' },
  { key: 'api', label: 'D3D12' },
];

/** Puts the stub in front of a page. Call before the first navigation. */
export async function stubService(page: Page, options: StubOptions = {}): Promise<void> {
  const settings = {
    analysis: {
      stutteringFactor: 2.5,
      stutteringThreshold: 25,
      movingAverageWindowSize: 500,
      intervalAverageWindowTime: 500,
      fpsValuesRoundingDigits: 1,
      outlierMethod: 'None',
      metrics: ANALYSIS.metrics.map((metric) => metric.key),
      lShapeMetric: 'frametimes',
    },
    paths: { captureDirectory: 'Documents/CapFrameX/Captures' },
    appearance: { theme: options.theme ?? 'dark', adaptToDesktop: options.adaptToDesktop ?? true },
    import: { offered: true },
  };

  // What the host leaves on the window before any page script. The dev host writes its own
  // afterwards, so this one is made to stay - and configurable, so a test that stubs the same
  // page again for another desktop replaces it.
  //
  // In the desktop host (`gate-page.ts`) the answers have to come from the address of its service: Playwright does not get between a page
  // and a scheme of the program's own, and the host lets the page ask nobody else.
  await page.addInitScript(({ desktop, address }) => {
    const globals = { apiBaseUrl: address ?? location.origin, token: 'stub', desktop };

    Object.defineProperty(window, '__CX__', { configurable: true, get: () => globals, set: () => undefined });
  }, { desktop: options.desktop ?? {}, address: process.env['CX_E2E_CDP_BASE'] ? serviceAddress() : null });

  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const json = (body: unknown) => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });

    if (path === '/api/events') {
      // An open stream with nothing in it. The page reconnects when it ends, which is all it does.
      return route.fulfill({ status: 200, contentType: 'text/event-stream', body: ': connected\n\n' });
    }

    if (path === '/api/health') {
      return json({ status: 'Healthy', service: 'stub', timestamp: '2026-11-20T16:10:00Z' });
    }

    if (path === '/api/settings') {
      if (request.method() === 'PATCH') {
        const patch = request.postDataJSON() as { appearance?: Partial<typeof settings.appearance> };

        Object.assign(settings.appearance, patch.appearance ?? {});
      }

      return json(settings);
    }

    if (path === '/api/records/import/sources') {
      return json({ sources: [], offered: true });
    }

    if (path === '/api/records') {
      const records = RECORDS.map((_, index) => summary(index));

      return json({ records, total: records.length });
    }

    if (path.endsWith('/analysis')) {
      return json(ANALYSIS);
    }

    if (path.endsWith('/series')) {
      return json(series());
    }

    if (/^\/api\/records\/record-\d+$/.test(path)) {
      const index = Number(path.split('-').pop()) - 1;

      return json({
        summary: summary(index),
        info: { gameName: RECORDS[index][0], processor: 'Core Ultra 9 285K', gpu: 'GeForce RTX 5090' },
        runs: [{ index: 0, durationSeconds: 60, frameCount: 8538, hasPcLatency: true, hasDisplayChange: true, hasGpuActive: true }],
        chips: CHIPS,
        source: { filePath: null, fileSize: null, modifiedUtc: null, indexVersion: 2 },
      });
    }

    return route.fulfill({ status: 404, contentType: 'application/json', body: '{}' });
  });
}
