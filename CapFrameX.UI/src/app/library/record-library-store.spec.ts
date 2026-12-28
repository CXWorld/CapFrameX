import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../core/config/runtime-config';
import { RecordSummaryDto } from '../data-access/contracts';
import { PAGE_SIZE, RecordLibraryStore } from './record-library-store';

/** jsdom has no EventSource, and the store opens the event stream when it is created. */
class FakeEventSource {
  static last: FakeEventSource | null = null;

  onopen: (() => void) | null = null;
  onmessage: ((event: MessageEvent<string>) => void) | null = null;
  onerror: (() => void) | null = null;

  constructor() {
    FakeEventSource.last = this;
  }

  /** The service says that the library is another one now. */
  changed(): void {
    const data = JSON.stringify({ type: 'records.changed', version: 1, sequence: 1, timestamp: '', payload: {} });

    this.onmessage?.({ data, lastEventId: '' } as MessageEvent<string>);
  }

  close(): void {
    // Nothing to close.
  }
}

/** A list of `count` records named by their place in it. */
function records(count: number, from = 0): RecordSummaryDto[] {
  return Array.from({ length: count }, (_, index) => ({
    id: `r${from + index}`,
    name: `record ${from + index}`,
    createdAt: '2026-12-08T10:00:00Z',
    durationSeconds: 60,
    runCount: 1,
    frameCount: 6000,
    sparkline: [],
    hasPcLatency: false,
    hasDisplayChange: false,
  }));
}

describe('RecordLibraryStore', () => {
  let store: RecordLibraryStore;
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

    store = TestBed.inject(RecordLibraryStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** The one list request that is open, after the effects have had their tick. */
  async function listRequest(): Promise<TestRequest> {
    await TestBed.tick();

    return http.expectOne((candidate) => candidate.url === '/api/records');
  }

  /** Types into the search box and waits until the typing counts as finished. */
  async function typeAndWait(text: string): Promise<void> {
    store.search.set(text);
    await TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve, 250));
    await TestBed.tick();
  }

  /** Answers the list request with a page of the given records out of `total`. */
  async function answer(request: TestRequest, page: RecordSummaryDto[], total: number): Promise<void> {
    request.flush({ records: page, total });

    // Twice: the first settles the answer, the second runs the effects that read it.
    await TestBed.tick();
    await TestBed.tick();
  }

  it('asks the service for the records without being told to', async () => {
    // The list is the first thing the view shows, and nothing else triggers it.
    await TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve, 400));
    await TestBed.tick();

    const request = http.expectOne((candidate) => candidate.url === '/api/records');
    request.flush({ records: [{ id: 'a', name: 'one', sparkline: [] }], total: 1 });

    // Twice: the first settles the resource, the second runs the effect that reads it.
    await TestBed.tick();
    await TestBed.tick();

    expect(store.loading()).toBe(false);
    expect(store.total()).toBe(1);

    // Nothing selected would mean an empty workspace beside a full list.
    expect(store.selectedId()).toBe('a');
  });

  it('reads one page first, and the next when asked', async () => {
    const first = await listRequest();

    expect(first.request.params.get('take')).toBe(String(PAGE_SIZE));
    expect(first.request.params.has('skip')).toBe(false);

    await answer(first, records(PAGE_SIZE), 450);

    expect(store.records().length).toBe(PAGE_SIZE);
    expect(store.complete()).toBe(false);

    store.loadMore();
    const second = http.expectOne((candidate) => candidate.url === '/api/records');

    expect(second.request.params.get('skip')).toBe(String(PAGE_SIZE));
    await answer(second, records(PAGE_SIZE, PAGE_SIZE), 450);

    expect(store.records().length).toBe(2 * PAGE_SIZE);
    expect(store.records()[PAGE_SIZE].id).toBe(`r${PAGE_SIZE}`);
  });

  it('asks for one further page at a time, and none once the list is complete', async () => {
    await answer(await listRequest(), records(PAGE_SIZE), PAGE_SIZE + 10);

    store.loadMore();
    store.loadMore();

    const next = http.match((candidate) => candidate.url === '/api/records');
    expect(next.length).toBe(1);

    await answer(next[0], records(10, PAGE_SIZE), PAGE_SIZE + 10);
    expect(store.complete()).toBe(true);

    store.loadMore();
    http.expectNone((candidate) => candidate.url === '/api/records');
  });

  it('does not list a record twice when a capture arrived between two pages', async () => {
    await answer(await listRequest(), records(PAGE_SIZE), 2 * PAGE_SIZE + 1);

    store.loadMore();

    // One new capture moved every record a place down: the next page starts with the last one.
    await answer(
      http.expectOne((candidate) => candidate.url === '/api/records'),
      records(PAGE_SIZE, PAGE_SIZE - 1),
      2 * PAGE_SIZE + 1,
    );

    const ids = store.records().map((record) => record.id);

    expect(new Set(ids).size).toBe(ids.length);
  });

  it('drops a page that was on its way when the query changed', async () => {
    await answer(await listRequest(), records(PAGE_SIZE), 1000);

    store.loadMore();
    const stale = http.expectOne((candidate) => candidate.url === '/api/records');

    await typeAndWait('doom');

    // The page for the old query was cancelled, and the new query starts over.
    expect(stale.cancelled).toBe(true);

    const fresh = await listRequest();

    expect(fresh.request.params.get('search')).toBe('doom');
    await answer(fresh, records(3, 900), 3);

    expect(store.records().map((record) => record.id)).toEqual(['r900', 'r901', 'r902']);
  });

  it('asks again for as much as it holds when the records change, and keeps the list meanwhile', async () => {
    await answer(await listRequest(), records(PAGE_SIZE), 1000);

    store.loadMore();
    await answer(http.expectOne((candidate) => candidate.url === '/api/records'), records(PAGE_SIZE, PAGE_SIZE), 1000);
    store.loadMore();
    await answer(http.expectOne((candidate) => candidate.url === '/api/records'), records(PAGE_SIZE, 2 * PAGE_SIZE), 1000);

    store.refresh();

    // Six hundred records, in the largest pages the service hands out.
    const requests = http.match((candidate) => candidate.url === '/api/records');

    expect(requests.map((request) => [request.request.params.get('skip'), request.request.params.get('take')])).toEqual([
      ['0', '500'],
      ['500', '100'],
    ]);
    expect(store.records().length).toBe(3 * PAGE_SIZE);
    expect(store.loading()).toBe(false);

    requests[0].flush({ records: records(500), total: 999 });
    requests[1].flush({ records: records(100, 500), total: 999 });
    await TestBed.tick();

    expect(store.records().length).toBe(600);
    expect(store.total()).toBe(999);
  });

  it('reads every page there is for a jump to the end', async () => {
    await answer(await listRequest(), records(PAGE_SIZE), 1100);

    const done = store.loadAll();

    for (const [skip, count] of [
      [PAGE_SIZE, 500],
      [PAGE_SIZE + 500, 400],
    ]) {
      await TestBed.tick();
      const request = http.expectOne((candidate) => candidate.url === '/api/records');

      expect(request.request.params.get('skip')).toBe(String(skip));
      expect(request.request.params.get('take')).toBe('500');
      request.flush({ records: records(count, skip), total: 1100 });
    }

    await done;

    expect(store.records().length).toBe(1100);
    expect(store.complete()).toBe(true);
    expect(store.loadingMore()).toBe(false);
  });

  it('asks for the order chosen, and divides the list the way that order allows', async () => {
    await answer(await listRequest(), records(3), 3);

    store.setSort('-averagefps');
    const fastest = await listRequest();

    expect(fastest.request.params.get('sort')).toBe('-averagefps');

    // Sections by date would cut an order by frame rate into pieces.
    expect(store.grouping()).toBe('none');
    await answer(fastest, records(3), 3);

    store.setSort('game');
    expect(store.grouping()).toBe('game');
    await answer(await listRequest(), records(3), 3);

    store.setSort('created');
    expect(store.grouping()).toBe('recent');
    await answer(await listRequest(), records(3), 3);
  });

  it('orders the list the way a grouping needs, keeping the direction where it can', async () => {
    await answer(await listRequest(), records(3), 3);

    store.setSort('created');
    await answer(await listRequest(), records(3), 3);

    // Oldest first stays oldest first: days are days either way round.
    store.setGrouping('date');
    expect(store.sort()).toBe('created');
    http.expectNone((candidate) => candidate.url === '/api/records');

    store.setGrouping('game');
    expect(store.sort()).toBe('game');
    await answer(await listRequest(), records(3), 3);

    store.setGrouping('recent');
    expect(store.sort()).toBe('-created');
    await answer(await listRequest(), records(3), 3);
  });

  it('narrows the list to one game, and reads the games only when asked', async () => {
    await answer(await listRequest(), records(3), 3);

    // The filter's menu was never opened: nothing asked for the games.
    http.expectNone('/api/records/games');

    store.loadGames();
    await TestBed.tick();
    http.expectOne('/api/records/games').flush(['Cyberpunk 2077', 'Doom']);
    await TestBed.tick();

    expect(store.games()).toEqual(['Cyberpunk 2077', 'Doom']);

    store.setGame('Doom');
    const narrowed = await listRequest();

    expect(narrowed.request.params.get('game')).toBe('Doom');
    await answer(narrowed, records(1), 1);

    store.setGame(null);
    expect((await listRequest()).request.params.has('game')).toBe(false);
  });

  describe('without a capture', () => {
    it('is empty once the service has said so, and no longer when the first one comes', async () => {
      expect(store.empty()).toBe(false);

      const request = await listRequest();
      expect(store.empty()).toBe(false);

      await answer(request, [], 0);
      expect(store.empty()).toBe(true);

      FakeEventSource.last?.changed();
      await answer(await listRequest(), records(1), 1);
      expect(store.empty()).toBe(false);
    });

    it('is not empty when nothing matches the search or the game', async () => {
      await answer(await listRequest(), records(1), 1);

      await typeAndWait('nothing like it');
      await answer(await listRequest(), [], 0);
      expect(store.records()).toEqual([]);
      expect(store.empty()).toBe(false);

      await typeAndWait('');
      await answer(await listRequest(), records(1), 1);

      store.setGame('Another game');
      await answer(await listRequest(), [], 0);
      expect(store.empty()).toBe(false);
    });

    it('does not claim it when the service gave no answer', async () => {
      (await listRequest()).flush(null, { status: 503, statusText: 'Service Unavailable' });
      await TestBed.tick();

      expect(store.loading()).toBe(false);
      expect(store.empty()).toBe(false);
    });
  });

  it('has the game of the last of two captures that come close together', async () => {
    await answer(await listRequest(), records(3), 3);

    store.loadGames();
    await TestBed.tick();
    const games = http.expectOne('/api/records/games');

    // Asked before the second one was there.
    FakeEventSource.last!.changed();
    games.flush(['Doom']);

    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 0));
      await TestBed.tick();
    }

    http.expectOne('/api/records/games').flush(['Cyberpunk 2077', 'Doom']);
    await new Promise((resolve) => setTimeout(resolve, 0));
    await TestBed.tick();
    expect(store.games()).toEqual(['Cyberpunk 2077', 'Doom']);

    await answer(await listRequest(), records(3), 3);
  });

  describe('choosing several records', () => {
    beforeEach(async () => answer(await listRequest(), records(10), 10));

    it('keeps them in the order they were chosen, apart from the open record', () => {
      store.toggle('r4');
      store.toggle('r1');
      store.toggle('r7');

      expect(store.selectedIds()).toEqual(['r4', 'r1', 'r7']);
      expect(store.selectedRecords().map((record) => record.name)).toEqual(['record 4', 'record 1', 'record 7']);
      expect(store.isChosen('r1')).toBe(true);

      // Choosing is not opening.
      expect(store.selectedId()).toBe('r0');

      store.toggle('r1');
      expect(store.selectedIds()).toEqual(['r4', 'r7']);
    });

    it('chooses one record alone with a plain click', () => {
      store.toggle('r4');
      store.toggle('r5');
      store.selectOnly('r2');

      expect(store.selectedIds()).toEqual(['r2']);
    });

    it('chooses a range from the last record chosen, either way round', () => {
      store.selectOnly('r3');
      store.selectRange('r6');

      expect(store.selectedIds()).toEqual(['r3', 'r4', 'r5', 'r6']);

      // A second Shift-click moves the end of the same range rather than starting another.
      store.selectRange('r1');

      expect(store.selectedIds()).toEqual(['r1', 'r2', 'r3']);
    });

    it('adds a range to what was chosen besides with Ctrl and Shift', () => {
      store.toggle('r0');
      store.toggle('r5');
      store.selectRange('r7', true);

      expect(store.selectedIds()).toEqual(['r0', 'r5', 'r6', 'r7']);
    });

    it('starts a range where the cursor was while nothing is chosen', () => {
      store.selectRange('r4', false, 'r2');

      expect(store.selectedIds()).toEqual(['r2', 'r3', 'r4']);

      store.clearSelection();
      store.selectRange('r4');

      // No start at all: the record alone.
      expect(store.selectedIds()).toEqual(['r4']);
    });

    it('outlasts a search, which a comparison is put together from', async () => {
      store.toggle('r2');
      await typeAndWait('something else');
      await answer(await listRequest(), records(3, 100), 3);

      store.toggle('r101');

      expect(store.selectedIds()).toEqual(['r2', 'r101']);
      expect(store.selectedRecords()[0].name).toBe('record 2');
    });

    it('chooses given records in their order, also ones the list does not hold', () => {
      store.toggle('r1');

      const elsewhere = { ...records(1, 500)[0] };

      store.choose([store.records()[6], elsewhere, store.records()[2], store.records()[6]]);

      expect(store.selectedIds()).toEqual(['r6', 'r500', 'r2']);
      expect(store.isChosen('r1')).toBe(false);

      // The range starts afresh: nothing was toggled since.
      store.selectRange('r4');
      expect(store.selectedIds()).toEqual(['r4']);
    });

    it('keeps a choice per view: what one scope chooses, another does not see', () => {
      const comparison = store.selection('comparison');
      const aggregation = store.selection('aggregation');

      comparison.toggle('r1');
      comparison.toggle('r5');
      aggregation.toggle('r2');

      expect(comparison.ids()).toEqual(['r1', 'r5']);
      expect(aggregation.ids()).toEqual(['r2']);
      expect(store.isChosen('r5', 'comparison')).toBe(true);
      expect(store.isChosen('r5', 'aggregation')).toBe(false);

      // Emptying the runs to aggregate leaves the comparison as it was put together.
      aggregation.clear();
      expect(aggregation.ids()).toEqual([]);
      expect(comparison.records().map((record) => record.name)).toEqual(['record 1', 'record 5']);

      // A caller that names no scope has one too, and it is none of the views'.
      expect(store.selectedIds()).toEqual([]);

      // The same choice every time it is asked for, so a view can keep it.
      expect(store.selection('comparison')).toBe(comparison);
    });

    it('starts a range where its own scope chose last, not where another one did', () => {
      store.toggle('r8', 'report');
      store.toggle('r2', 'comparison');

      store.selectRange('r4', false, null, 'comparison');

      expect(store.selection('comparison').ids()).toEqual(['r2', 'r3', 'r4']);
      expect(store.selection('report').ids()).toEqual(['r8']);
    });

    it('takes a deleted record out of every choice, and shows an edit in every one', () => {
      store.toggle('r3', 'comparison');
      store.toggle('r3', 'report');
      store.toggle('r4', 'report');

      store.replace({ ...store.records()[3], gameName: 'Renamed' });
      expect(store.selection('comparison').records()[0].gameName).toBe('Renamed');
      expect(store.selection('report').records()[0].gameName).toBe('Renamed');

      store.forget('r3');
      expect(store.selection('comparison').ids()).toEqual([]);
      expect(store.selection('report').ids()).toEqual(['r4']);
    });
  });

  describe('changes made in this window', () => {
    beforeEach(async () => answer(await listRequest(), records(5), 5));

    it('shows an edit wherever the record is, before the service says it changed', () => {
      store.select('r2');
      store.toggle('r2');

      store.replace({ ...records(1, 2)[0], comment: 'DLSS Quality' });

      expect(store.records()[2].comment).toBe('DLSS Quality');
      expect(store.selected()?.comment).toBe('DLSS Quality');
      expect(store.selectedRecords()[0].comment).toBe('DLSS Quality');
    });

    it('takes a deleted record out, and opens the one that takes its place', () => {
      store.select('r2');
      store.toggle('r2');
      store.toggle('r3');

      store.forget('r2');

      expect(store.records().map((record) => record.id)).toEqual(['r0', 'r1', 'r3', 'r4']);
      expect(store.total()).toBe(4);
      expect(store.selectedIds()).toEqual(['r3']);
      expect(store.selectedId()).toBe('r3');

      // At the end of the list the one before it opens.
      store.select('r4');
      store.forget('r4');

      expect(store.selectedId()).toBe('r3');
    });
  });

  it('keeps the open record when the list no longer holds it', async () => {
    await answer(await listRequest(), records(5), 5);

    store.select('r3');
    await typeAndWait('nothing like it');
    await answer(await listRequest(), [], 0);

    // The workspace beside the list still shows what it showed.
    expect(store.selected()?.id).toBe('r3');
  });
});
