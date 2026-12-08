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
}

/** What the stubbed library saw, for the tests to check. */
export interface Library {
  readonly records: StubRecord[];
  readonly listRequests: URL[];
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
    // One capture every 40 minutes, newest first, ending an hour before the test runs.
    createdAt: new Date(now - 3_600_000 - index * 2_400_000).toISOString(),
    durationSeconds: [20, 30, 60][index % 3],
    runCount: 1,
    frameCount: Math.round(averageFps * 60),
    sparkline: Array.from({ length: 64 }, (_, point) => base * (1 + 0.15 * Math.sin(point / 3 + index))),
    processor: 'Core Ultra 9 285K',
    gpu: 'GeForce RTX 5090',
    hasPcLatency: false,
    hasDisplayChange: false,
    averageFps,
    p1Fps: averageFps * 0.7,
    p99Fps: averageFps * 1.25,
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
  };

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

  return library;
}
