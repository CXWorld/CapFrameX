import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../core/config/runtime-config';
import { ImportRunDto, ImportSourcesResponse } from '../data-access/import-contracts';
import { ImportRun, NO_IMPORT } from './import-run';

/** An event stream the test speaks through. */
class FakeEventSource {
  static last: FakeEventSource | null = null;

  onmessage: ((event: { data: string; lastEventId: string }) => void) | null = null;

  constructor() {
    FakeEventSource.last = this;
  }

  close(): void {
    // Nothing to close.
  }

  send(run: ImportRunDto): void {
    this.onmessage?.({ data: JSON.stringify({ type: 'import.changed', version: 1, sequence: 1, timestamp: '', payload: run }), lastEventId: '' });
  }
}

const SOURCES: ImportSourcesResponse = {
  sources: [
    { path: 'C:/captures', origin: 'CapFrameX 1.x captures', captureCount: 20, bytes: 3000, listed: true },
    { path: 'E:/more', origin: 'CapFrameX 1.x observed folder', captureCount: 5, bytes: 500, listed: false },
  ],
  offered: false,
  freeBytes: 4000,
};

const RUNNING: ImportRunDto = { ...NO_IMPORT, state: 'running', total: 25, done: 3, imported: 3 };
const FINISHED: ImportRunDto = { ...NO_IMPORT, state: 'finished', total: 25, done: 25, imported: 25 };

describe('ImportRun', () => {
  let run: ImportRun;
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    (globalThis as { EventSource?: unknown }).EventSource = FakeEventSource;

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
      ],
    });

    run = TestBed.inject(ImportRun);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    // The library asks for its list on its own; that is not what these tests are about.
    lists().forEach((request) => request.flush({ records: [], total: 0 }));
    http.verify();
    vi.useRealTimers();
  });

  const lists = () => http.match((request) => request.url === '/api/records').filter((request) => !request.cancelled);
  const asked = () => http.match('/api/records/import/run');

  async function watch(state: ImportRunDto = NO_IMPORT, answer = SOURCES): Promise<void> {
    run.watch();
    TestBed.tick();
    http.expectOne('/api/records/import/sources').flush(answer);
    asked().forEach((request) => request.flush(state));
    await vi.advanceTimersByTimeAsync(0);
    TestBed.tick();
  }

  it('asks nothing until somebody wants to know', () => {
    TestBed.tick();

    http.expectNone('/api/records/import/sources');
    expect([run.settled(), run.offered(), run.running()]).toEqual([false, true, false]);
  });

  it('adds up what there is, and says whether it fits', async () => {
    await watch();

    expect([run.settled(), run.captureCount(), run.bytes(), run.tooLarge()]).toEqual([true, 25, 3500, false]);
  });

  it('knows that a drive is too small, and nothing where the service does not say', async () => {
    await watch(NO_IMPORT, { ...SOURCES, freeBytes: 3499 });
    expect(run.tooLarge()).toBe(true);
  });

  it('takes a drive nobody can judge for large enough', async () => {
    await watch(NO_IMPORT, { ...SOURCES, freeBytes: null });
    expect(run.tooLarge()).toBe(false);
  });

  it('finds an import that was started before the page was', async () => {
    await watch(RUNNING);

    expect(run.running()).toBe(true);
    expect(run.run().done).toBe(3);
  });

  it('follows the events, and asks as well for the one that is lost', async () => {
    await watch(RUNNING);

    FakeEventSource.last!.send({ ...RUNNING, done: 10 });
    expect(run.run().done).toBe(10);

    // The event of the end never comes.
    await vi.advanceTimersByTimeAsync(ImportRun.AskEveryMs);
    const [request] = asked();
    request.flush(FINISHED);
    await vi.advanceTimersByTimeAsync(0);
    TestBed.tick();

    expect([run.running(), run.ended()]).toEqual([false, true]);

    // What there is to import has changed, and so has the list.
    http.expectOne('/api/records/import/sources').flush({ ...SOURCES, sources: [], offered: true });
    await vi.advanceTimersByTimeAsync(10 * ImportRun.AskEveryMs);
    expect(asked()).toEqual([]);
    expect(run.sources()).toEqual([]);
  });

  it('goes on asking when the service is away for a moment', async () => {
    await watch(RUNNING);

    await vi.advanceTimersByTimeAsync(ImportRun.AskEveryMs);
    asked()[0].error(new ProgressEvent('error'));
    await vi.advanceTimersByTimeAsync(ImportRun.AskEveryMs);

    expect(asked().length).toBe(1);
  });

  it('starts everything without naming a folder, or the one the user named', async () => {
    const all = run.start();
    const [first] = asked();
    expect([first.request.method, first.request.body]).toEqual(['POST', {}]);
    first.flush(RUNNING);
    expect(await all).toBe(true);

    const one = run.start('D:/old');
    const [second] = asked();
    expect(second.request.body).toEqual({ path: 'D:/old' });
    second.flush({ title: 'An import is running already.', detail: 'Wait for it to end.' }, { status: 409, statusText: 'Conflict' });

    expect(await one).toBe(false);
    expect(run.refusal()).toBe('An import is running already. Wait for it to end.');
    expect(run.running()).toBe(true);
  });

  it('puts a result away here and in the service', async () => {
    await watch(FINISHED);
    expect(run.ended()).toBe(true);

    run.dismiss();

    expect(run.ended()).toBe(false);
    const [request] = asked();
    expect(request.request.method).toBe('DELETE');
    request.flush(NO_IMPORT);
  });
});
