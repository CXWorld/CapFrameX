import { Page } from '@playwright/test';

/** What `/api/records/import/run` answers. */
export interface StubImportRun {
  state: 'none' | 'running' | 'finished' | 'cancelled' | 'failed';
  total: number;
  done: number;
  imported: number;
  alreadyKnown: number;
  failed: number;
  totalBytes: number;
  doneBytes: number;
  waiting: boolean;
  failures: { file: string; reason: string }[];
  error: string | null;
}

export interface StubImportSource {
  path: string;
  origin: string;
  captureCount: number;
  bytes: number;
  databaseBytes: number;
  listed: boolean;
}

export const NO_RUN: StubImportRun = {
  state: 'none',
  total: 0,
  done: 0,
  imported: 0,
  alreadyKnown: 0,
  failed: 0,
  totalBytes: 0,
  doneBytes: 0,
  waiting: false,
  failures: [],
  error: null,
};

/** 1.x's usual folder, which is the one the service watches, and one somebody had it show. */
export const EARLIER: StubImportSource[] = [
  {
    path: 'C:\\Users\\Player\\Documents\\CapFrameX\\Captures',
    origin: 'CapFrameX 1.x captures',
    captureCount: 306,
    bytes: 506_500_000,
    databaseBytes: 168_800_000,
    listed: true,
  },
  { path: 'D:\\Benchmarks', origin: 'CapFrameX 1.x observed folder', captureCount: 12, bytes: 19_900_000, databaseBytes: 6_600_000, listed: false },
];

const FAILURES = [
  { file: 'D:\\Benchmarks\\notes.json', reason: 'The file is no capture, or it is damaged.' },
  { file: 'D:\\Benchmarks\\CapFrameX-Cyberpunk2077.exe-2025-03-14T201512.json', reason: 'The file is empty.' },
];

/** The service's import as the page sees it. The test says how far it is; the page asks every second. */
export interface ImportFixture {
  run: StubImportRun;
  sources: StubImportSource[];
  offered: boolean;
  freeBytes: number | null;

  /** What was asked for: the bodies of every start, and the other calls by name. */
  readonly starts: unknown[];
  readonly calls: string[];

  /** Keeps the suggestions back, for a page that is quicker than the service. */
  hold: Promise<void> | null;
}

export function importFixture(options: Partial<ImportFixture> = {}): ImportFixture {
  return { run: NO_RUN, sources: EARLIER, offered: false, freeBytes: 214_000_000_000, hold: null, ...options, starts: [], calls: [] };
}

const totals = (sources: StubImportSource[]) => ({
  total: sources.reduce((sum, source) => sum + source.captureCount, 0),
  totalBytes: sources.reduce((sum, source) => sum + source.bytes, 0),
});

/** So many of them done. */
export function advance(fixture: ImportFixture, done: number): void {
  const { total, totalBytes } = totals(fixture.sources);

  fixture.run = { ...NO_RUN, state: 'running', total, totalBytes, done, imported: done, doneBytes: Math.round((totalBytes * done) / total) };
}

/** All of them done, two of them in vain. */
export function finish(fixture: ImportFixture): void {
  const { total, totalBytes } = totals(fixture.sources);

  fixture.run = {
    ...NO_RUN,
    state: 'finished',
    total,
    totalBytes,
    done: total,
    doneBytes: totalBytes,
    imported: total - 6,
    alreadyKnown: 4,
    failed: 2,
    failures: FAILURES,
  };
  fixture.sources = [];
  fixture.offered = true;
}

/** Answers the import's routes from the fixture. After `stubService`, so that it wins over it. */
export async function stubImport(page: Page, fixture: ImportFixture): Promise<void> {
  const answer = (body: unknown, status = 200) => ({ status, contentType: 'application/json', body: JSON.stringify(body) });

  await page.route('**/api/records/import/sources', async (route) => {
    await fixture.hold;
    await route.fulfill(answer({ sources: fixture.sources, offered: fixture.offered, freeBytes: fixture.freeBytes }));
  });

  await page.route('**/api/records/import/run', async (route) => {
    const method = route.request().method();

    if (method === 'POST') {
      fixture.starts.push(route.request().postDataJSON());
      advance(fixture, 0);
    } else if (method === 'DELETE') {
      fixture.calls.push('dismiss');
      fixture.run = NO_RUN;
    }

    await route.fulfill(answer(fixture.run, method === 'POST' ? 202 : 200));
  });

  await page.route('**/api/records/import/run/cancel', async (route) => {
    fixture.calls.push('cancel');
    fixture.run = { ...fixture.run, state: 'cancelled' };
    fixture.offered = true;
    await route.fulfill(answer(fixture.run));
  });
}
