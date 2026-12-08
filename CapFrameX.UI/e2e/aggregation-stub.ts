import { Page } from '@playwright/test';

import { StubRecord, detail } from './library-stub';

/**
 * The record library and `/api/aggregation`, answered from this file for the aggregation view.
 *
 * Registered after `stubService`, so its routes are asked first. The preview applies the service's
 * rules to fixed numbers per record - the first capture decides the game, a capture of another
 * game is left out with the service's sentence, the median of the related metric, the outliers
 * beyond the percentage - so a test can change the choice and the options and see the view follow.
 * The numbers themselves are the service's business and are tested there.
 */

interface Fixture {
  readonly id: string;
  readonly game: string;
  readonly process: string;
  readonly comment: string;
  readonly minute: number;
  readonly average: number;
  readonly p1: number;
  readonly p0dot2: number;
  readonly runCount?: number;
}

const FIXTURES: readonly Fixture[] = [
  { id: 'agg-1', game: 'Cyberpunk 2077', process: 'Cyberpunk2077.exe', comment: 'RT Ultra, DLSS Q', minute: 2, average: 141.6, p1: 99.1, p0dot2: 86.4 },
  { id: 'agg-2', game: 'Cyberpunk 2077', process: 'Cyberpunk2077.exe', comment: 'RT Ultra, DLSS Q', minute: 4, average: 141.2, p1: 98.7, p0dot2: 86.1 },
  { id: 'agg-3', game: 'Cyberpunk 2077', process: 'Cyberpunk2077.exe', comment: 'RT Ultra, DLSS Q', minute: 6, average: 136.9, p1: 92.4, p0dot2: 71.8 },
  { id: 'agg-4', game: 'Cyberpunk 2077', process: 'Cyberpunk2077.exe', comment: 'RT Ultra, DLSS Q', minute: 8, average: 142.0, p1: 99.6, p0dot2: 87.0 },
  { id: 'agg-5', game: 'Cyberpunk 2077', process: 'Cyberpunk2077.exe', comment: 'RT Overdrive, native', minute: -30, average: 71.4, p1: 52.2, p0dot2: 44.9 },
  { id: 'agg-6', game: 'Cyberpunk 2077', process: 'Cyberpunk2077.exe', comment: '3 runs aggregated', minute: -90, average: 139.8, p1: 97.9, p0dot2: 84.6, runCount: 3 },
  { id: 'agg-7', game: 'Starfield', process: 'Starfield.exe', comment: 'New Atlantis', minute: -20, average: 88.3, p1: 61.0, p0dot2: 52.4 },
  { id: 'agg-8', game: 'Starfield', process: 'Starfield.exe', comment: 'Akila City', minute: -29, average: 94.0, p1: 66.3, p0dot2: 57.0 },
];

/** The capture that saving writes, as the library lists it afterwards. */
const SAVED_ID = 'agg-saved';

interface PreviewRequest {
  recordIds: string[];
  secondMetric?: string;
  thirdMetric?: string;
  relatedMetric?: 'average' | 'second' | 'third';
  outlierPercentage?: number;
  includeOutliers?: boolean;
}

/** What the stubbed aggregation saw. */
export interface AggregationService {
  readonly previews: PreviewRequest[];
  readonly saves: PreviewRequest[];
  readonly settingsPatches: unknown[];

  /** The records whose detail was asked for. */
  readonly details: string[];
}

function record(fixture: Fixture): StubRecord {
  const seconds = 60 * (fixture.runCount ?? 1);
  // Fixed moments, so no picture depends on the day it is taken.
  const createdAt = new Date(Date.UTC(2026, 10, 20, 15, 0) + fixture.minute * 60_000).toISOString();

  return {
    id: fixture.id,
    name: `CapFrameX-${fixture.process}-2026-11-20`,
    gameName: fixture.game,
    processName: fixture.process.replace('.exe', ''),
    comment: fixture.comment,
    createdAt,
    durationSeconds: seconds,
    runCount: fixture.runCount ?? 1,
    frameCount: Math.round(fixture.average * seconds),
    sparkline: Array.from({ length: 64 }, (_, i) => 1000 / fixture.average + Math.sin(i * 1.7 + fixture.minute) * 0.9),
    processor: 'Core Ultra 9 285K',
    gpu: 'GeForce RTX 5090',
    hasPcLatency: false,
    hasDisplayChange: false,
    averageFps: fixture.average,
    p1Fps: fixture.p1,
    p99Fps: fixture.average * 1.25,
  };
}

function value(fixture: Fixture, key: string): number | null {
  switch (key) {
    case 'none':
      return null;
    case 'p1':
      return fixture.p1;
    case 'p0dot2':
      return fixture.p0dot2;
    case 'p5':
      return Math.round((fixture.p1 + 9.3) * 10) / 10;
    default:
      return Math.round(fixture.average * 0.8 * 10) / 10;
  }
}

function median(values: number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  const middle = sorted.length / 2;

  return sorted.length % 2 === 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[Math.floor(middle)];
}

function mean(values: number[]): number {
  return Math.round((values.reduce((sum, entry) => sum + entry, 0) / values.length) * 10) / 10;
}

/** The service's preview, by its rules, over the fixed numbers. */
function preview(request: PreviewRequest, settings: Required<Omit<PreviewRequest, 'recordIds' | 'includeOutliers'>>) {
  const options = {
    secondMetric: request.secondMetric ?? settings.secondMetric,
    thirdMetric: request.thirdMetric ?? settings.thirdMetric,
    relatedMetric: request.relatedMetric ?? settings.relatedMetric,
    outlierPercentage: request.outlierPercentage ?? settings.outlierPercentage,
  };
  const chosen = request.recordIds.map((id) => FIXTURES.find((fixture) => fixture.id === id)).filter((f): f is Fixture => !!f);
  const first = chosen[0];
  const counted = chosen.filter((fixture) => fixture.process === first?.process);
  const pick = (fixture: Fixture) =>
    options.relatedMetric === 'second'
      ? value(fixture, options.secondMetric)
      : options.relatedMetric === 'third'
        ? value(fixture, options.thirdMetric)
        : fixture.average;
  const middle = counted.length >= 2 ? median(counted.map((fixture) => pick(fixture) ?? 0)) : null;
  const deviation = (fixture: Fixture) => (middle === null ? null : (((pick(fixture) ?? 0) - middle) / middle) * 100);
  const outlier = (fixture: Fixture) => counted.length >= 2 && Math.abs(deviation(fixture) ?? 0) > options.outlierPercentage;
  const outliers = counted.filter(outlier).length;
  const result = (fixtures: Fixture[]) => ({
    average: mean(fixtures.map((fixture) => fixture.average)),
    second: options.secondMetric === 'none' ? null : mean(fixtures.map((fixture) => value(fixture, options.secondMetric) ?? 0)),
    third: options.thirdMetric === 'none' ? null : mean(fixtures.map((fixture) => value(fixture, options.thirdMetric) ?? 0)),
    runs: fixtures.length,
    frames: fixtures.reduce((sum, fixture) => sum + record(fixture).frameCount, 0),
    durationSeconds: fixtures.reduce((sum, fixture) => sum + record(fixture).durationSeconds, 0),
  });
  const canAggregate = counted.length >= 2;

  return {
    gameName: first?.game ?? null,
    processName: first?.process ?? null,
    options,
    runs: chosen.map((fixture) =>
      fixture.process === first.process
        ? {
            recordId: fixture.id,
            record: record(fixture),
            average: fixture.average,
            second: value(fixture, options.secondMetric),
            third: value(fixture, options.thirdMetric),
            deviation: deviation(fixture),
            outlier: outlier(fixture),
            leftOut: null,
          }
        : {
            recordId: fixture.id,
            record: record(fixture),
            average: null,
            second: null,
            third: null,
            deviation: null,
            outlier: false,
            leftOut: `Recorded from ${fixture.process}, the first capture from ${first.process}. An aggregate holds the runs of one game.`,
          },
    ),
    median: middle,
    counted: counted.length,
    outliers,
    canAggregate,
    reason: canAggregate
      ? null
      : chosen.length === 1
        ? 'One capture is chosen. Choose at least one more of the same game: each capture is a run.'
        : 'Only one of the chosen captures counts. Aggregating needs at least two captures of one game.',
    result: canAggregate ? result(counted) : null,
    withoutOutliers: canAggregate && outliers > 0 && outliers < counted.length ? result(counted.filter((f) => !outlier(f))) : null,
  };
}

/** Puts the library and the aggregation in front of a page, after `stubService`. */
export async function stubAggregation(page: Page): Promise<AggregationService> {
  const service: AggregationService = { previews: [], saves: [], settingsPatches: [], details: [] };
  const settings = { secondMetric: 'p1', thirdMetric: 'p0dot2', relatedMetric: 'second' as const, outlierPercentage: 3 };
  const records = FIXTURES.map(record);
  let saved: StubRecord | null = null;

  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const json = (body: unknown, status = 200) =>
      route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });

    if (path === '/api/records' && request.method() === 'GET') {
      // In the order of a game section: game, then newest first.
      const listed = [...records, ...(saved ? [saved] : [])].sort(
        (a, b) => (a.gameName ?? '').localeCompare(b.gameName ?? '') || b.createdAt.localeCompare(a.createdAt),
      );

      return json({ records: listed, total: listed.length });
    }

    if (path === '/api/records/games') {
      return json(['Cyberpunk 2077', 'Starfield']);
    }

    const one = /^\/api\/records\/([a-z0-9-]+)$/.exec(path);
    const found = one ? [...records, ...(saved ? [saved] : [])].find((candidate) => candidate.id === one[1]) : undefined;

    if (found && request.method() === 'GET') {
      service.details.push(found.id);

      return json(detail(found));
    }

    if (path === '/api/analysis/metrics') {
      return json(
        [
          ['average', 'Average'],
          ['p5', 'P5'],
          ['p1', 'P1'],
          ['p0dot2', 'P0.2'],
          ['p0dot1', 'P0.1'],
          ['onePercentLowAverage', '1% low'],
          ['gpuActiveAverage', 'GPU busy average'],
        ].map(([key, name]) => ({ key, name, label: name, description: name, source: key.startsWith('gpu') ? 'gpuActive' : 'frametimes' })),
      );
    }

    if (path === '/api/settings' && request.method() === 'PATCH') {
      const patch = request.postDataJSON() as { aggregation?: Partial<typeof settings> };

      if (patch.aggregation) {
        service.settingsPatches.push(patch.aggregation);
        Object.assign(settings, patch.aggregation);

        return json({});
      }

      return route.fallback();
    }

    if (path === '/api/aggregation/preview') {
      const body = request.postDataJSON() as PreviewRequest;

      service.previews.push(body);

      return json(preview(body, settings));
    }

    if (path === '/api/aggregation' && request.method() === 'POST') {
      const body = request.postDataJSON() as PreviewRequest;
      const answer = preview(body, settings);

      service.saves.push(body);

      if (!answer.canAggregate) {
        return json({ title: 'The chosen captures cannot be aggregated.', detail: answer.reason, status: 409 }, 409);
      }

      if (saved) {
        return json(
          { title: 'These runs are aggregated already.', detail: `These runs are saved already, as '${saved.name}'.`, status: 409, recordId: saved.id },
          409,
        );
      }

      const result = answer.withoutOutliers && !body.includeOutliers ? answer.withoutOutliers : answer.result!;

      saved = {
        ...records[0],
        id: SAVED_ID,
        name: 'CapFrameX-Cyberpunk2077.exe-2026-11-20T151204',
        comment: '',
        createdAt: new Date(Date.UTC(2026, 10, 20, 15, 12)).toISOString(),
        runCount: result.runs,
        frameCount: result.frames,
        durationSeconds: result.durationSeconds,
        averageFps: result.average,
      };

      return json(
        {
          fileName: 'CapFrameX-Cyberpunk2077.exe-2026-11-20T151204.json',
          record: saved,
          result,
          includesOutliers: !!body.includeOutliers && answer.outliers > 0,
        },
        201,
      );
    }

    return route.fallback();
  });

  return service;
}

/** The record saving writes. */
export const SAVED_RECORD_ID = SAVED_ID;
