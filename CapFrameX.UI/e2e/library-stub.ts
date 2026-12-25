import { Page } from '@playwright/test';

/**
 * A record library of any size, answered from this file.
 *
 * For the browser tests of the record library: registered after `stubService`, so its routes are
 * asked first, with a library large enough to need paging and a virtual list. Everything is
 * computed from the index and the time the stub was made, so every run sees the same records.
 */

const GAMES = [
  'Cyberpunk 2077',
  'Doom: The Dark Ages',
  'Kingdom Come: Deliverance II',
  'S.T.A.L.K.E.R. 2',
  'Counter-Strike 2',
  'Mafia: The Old Country',
  'Crysis Remastered',
  'Dying Light: The Beast',
];

export interface StubRecord {
  id: string;
  name: string;
  gameName: string | null;
  processName: string | null;
  comment: string | null;
  createdAt: string;
  durationSeconds: number;
  runCount: number;
  frameCount: number;
  sparkline: number[];
  processor: string;
  gpu: string;
  hasPcLatency: boolean;
  hasDisplayChange: boolean;
  averageFps: number;
  p1Fps: number;
  p99Fps: number;
  inDatabase?: boolean;
}

/** What the stubbed library saw, for the tests to check. */
export interface Library {
  readonly records: StubRecord[];
  readonly listRequests: URL[];

  /** The bodies of the edits the page sent, by record. */
  readonly edits: { id: string; patch: Record<string, string> }[];

  /** The records the page deleted. */
  readonly deleted: string[];

  /** What it asked for as files: a record, several by their ids, or all. */
  readonly exports: (string | string[])[];
}

/** Frame times that wander and jitter like a capture's, the same for the same index every run. */
function sparkline(index: number, base: number): number[] {
  let state = (index + 1) * 2654435761;
  const random = () => {
    state = (state ^ (state << 13)) >>> 0;
    state = (state ^ (state >>> 17)) >>> 0;
    state = (state ^ (state << 5)) >>> 0;

    return state / 4294967296;
  };

  let wander = 0;
  const points = Array.from({ length: 64 }, () => {
    wander = (wander + (random() - 0.5) * 0.12) * 0.9;

    return base * (1 + wander + (random() - 0.5) * 0.18);
  });

  // A stutter in every other capture, where the sparkline shows one.
  if (index % 2 === 0) {
    points[20 + (index % 30)] = base * 3.2;
  }

  return points;
}

function record(index: number, now: number): StubRecord {
  const game = GAMES[index % GAMES.length];
  const averageFps = 60 + ((index * 37) % 240);
  const base = 1000 / averageFps;

  return {
    id: `record-${index + 1}`,
    name: `${game} ${index + 1}`,
    gameName: game,
    processName: null,
    comment: index % 3 === 0 ? `Run ${index + 1}, preset ${['Low', 'High', 'Ultra'][index % 3]}` : null,
    // Newest first, an hour before the test runs, then further and further apart: a few a day at
    // first, about two years back at the five thousandth - so every kind of section turns up.
    createdAt: new Date(now - 3_600_000 * (1 + index * 0.7 + index * index * 0.0006)).toISOString(),
    durationSeconds: [20, 30, 60][index % 3],
    runCount: 1,
    frameCount: Math.round(averageFps * 60),
    sparkline: sparkline(index, base),
    processor: 'Core Ultra 9 285K',
    gpu: 'GeForce RTX 5090',
    hasPcLatency: false,
    hasDisplayChange: false,
    averageFps,
    p1Fps: averageFps * 0.7,
    p99Fps: averageFps * 1.25,
    // Every fourth is a file so far.
    inDatabase: index % 4 !== 1,
  };
}

/** Orders like `RecordLibrary.Order` in the service: one field, a minus for descending. */
function sorted(records: StubRecord[], sort: string): StubRecord[] {
  const descending = sort.startsWith('-');
  const field = sort.replace(/^[-+]/, '');
  const key: (record: StubRecord) => string | number =
    field === 'game'
      ? (record) => (record.gameName ?? '').toLowerCase()
      : field === 'averagefps'
        ? (record) => record.averageFps
        : (record) => record.createdAt;

  return [...records].sort((a, b) => {
    const order = key(a) < key(b) ? -1 : key(a) > key(b) ? 1 : 0;

    // Within one game the service puts the newest first, whichever way the games run.
    const tie = field === 'game' ? b.createdAt.localeCompare(a.createdAt) : 0;

    return (descending ? -order : order) || tie;
  });
}

/** Answers `/api/records` from a library of `size` records. */
export async function stubLibrary(page: Page, size: number): Promise<Library> {
  const now = Date.now();
  const library: Library = {
    records: Array.from({ length: size }, (_, index) => record(index, now)),
    listRequests: [],
    edits: [],
    deleted: [],
    exports: [],
  };

  await page.route(
    (url) => /^\/api\/records\/(record-\d+\/file|export)$/.test(url.pathname),
    async (route) => {
      const id = /record-\d+/.exec(route.request().url())?.[0];
      const ids = (route.request().postDataJSON() as { ids?: string[] } | null)?.ids;
      const headers = { 'Access-Control-Allow-Origin': '*', 'Access-Control-Expose-Headers': 'Content-Disposition' };

      library.exports.push(id ?? ids ?? 'all');

      return id
        ? route.fulfill({ status: 200, contentType: 'application/json', body: '{}', headers: { ...headers, 'Content-Disposition': 'attachment; filename=CapFrameX-Game.exe-2026-12-08T161002.json' } })
        : route.fulfill({
            status: 200,
            contentType: 'application/zip',
            body: `PK…CapFrameX export: ${ids?.length ?? size} of ${ids?.length ?? size}`,
            headers: { ...headers, 'Content-Disposition': 'attachment; filename=CapFrameX-captures-2026-12-25T160000.zip' },
          });
    },
  );

  await page.route(
    (url) => url.pathname === '/api/records/games',
    (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([...new Set(library.records.map((candidate) => candidate.gameName ?? ''))].filter(Boolean).sort()),
      }),
  );

  await page.route(
    (url) => url.pathname === '/api/records',
    async (route) => {
      const url = new URL(route.request().url());
      const search = (url.searchParams.get('search') ?? '').toLowerCase();
      const game = url.searchParams.get('game');
      const skip = Number(url.searchParams.get('skip') ?? 0);
      const take = Math.min(500, Number(url.searchParams.get('take') ?? 200));

      library.listRequests.push(url);

      const matching = sorted(
        library.records.filter(
          (candidate) =>
            (!search || candidate.name.toLowerCase().includes(search) || (candidate.comment ?? '').toLowerCase().includes(search)) &&
            (!game || candidate.gameName === game),
        ),
        url.searchParams.get('sort') ?? '-created',
      );

      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ records: matching.slice(skip, skip + take), total: matching.length }),
      });
    },
  );

  // One record: read as the analysis view and the editor open it, changed, deleted. The analysis
  // and the series are the shared stub's. Changes stay, so the list reads them back.
  await page.route(
    (url) => /^\/api\/records\/record-\d+$/.test(url.pathname),
    async (route) => {
      const request = route.request();
      const id = new URL(request.url()).pathname.split('/').pop()!;
      const index = library.records.findIndex((candidate) => candidate.id === id);
      const found = library.records[index];

      if (!found) {
        return route.fulfill({
          status: 404,
          contentType: 'application/problem+json',
          body: JSON.stringify({ title: 'Record not found.', status: 404 }),
        });
      }

      if (request.method() === 'DELETE') {
        library.records.splice(index, 1);
        library.deleted.push(id);

        return route.fulfill({ status: 204 });
      }

      if (request.method() === 'PATCH') {
        const patch = request.postDataJSON() as Record<string, string>;

        library.edits.push({ id, patch });

        if (patch['gameName'] !== undefined) {
          found.gameName = patch['gameName'] || null;
        }

        if (patch['comment'] !== undefined) {
          found.comment = patch['comment'] || null;
        }

        if (patch['processor'] !== undefined) {
          found.processor = patch['processor'];
        }

        if (patch['gpu'] !== undefined) {
          found.gpu = patch['gpu'];
        }
      }

      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(detail(found)) });
    },
  );

  return library;
}

/** What `GET /api/records/{id}` answers for a stubbed record. */
export function detail(record: StubRecord) {
  return {
    summary: record,
    info: {
      gameName: record.gameName,
      comment: record.comment,
      processor: record.processor,
      gpu: record.gpu,
      systemRam: '32 GB DDR5-6400',
    },
    runs: [
      {
        index: 0,
        durationSeconds: record.durationSeconds,
        frameCount: record.frameCount,
        hasPcLatency: false,
        hasDisplayChange: false,
        hasGpuActive: false,
      },
    ],
    chips: [
      { key: 'cpu', label: record.processor },
      { key: 'gpu', label: record.gpu },
    ],
    source: { filePath: record.inDatabase === false ? `C:\\Captures\\${record.id}.json` : null, fileSize: null, modifiedUtc: null, indexVersion: 2, inDatabase: record.inDatabase !== false },
  };
}
