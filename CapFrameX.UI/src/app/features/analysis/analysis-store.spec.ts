import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../../core/config/runtime-config';
import { AnalysisStore } from './analysis-store';
import { RecordEditor } from '../../library/record-editor';
import { RecordLibraryStore } from '../../library/record-library-store';

/** jsdom has no EventSource, and the library store opens the event stream when it is created. */
class FakeEventSource {
  close(): void {
    // Nothing to close.
  }
}

describe('AnalysisStore', () => {
  let store: AnalysisStore;
  let library: RecordLibraryStore;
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

    store = TestBed.inject(AnalysisStore);
    library = TestBed.inject(RecordLibraryStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    // The tile row is a setting; the store asks for the settings on its own.
    http.match((request) => request.url === '/api/settings').forEach((request) => request.flush({}));
    // The library asks for the list on its own; this is not what these tests are about.
    http.match((request) => request.url === '/api/records').forEach((request) => request.flush({ records: [], total: 0 }));
    http.verify();
  });

  it('asks for nothing while nothing is selected', async () => {
    await TestBed.tick();

    http.expectNone((request) => request.url.startsWith('/api/records/'));
    expect(store.detail()).toBeNull();
  });

  it('reads the record and its numbers as soon as one is selected', async () => {
    library.select('abc');
    await TestBed.tick();

    http.expectOne('/api/records/abc').flush({ chips: [{ key: 'gpu', label: 'RTX 5090' }] });
    http.expectOne('/api/records/abc/analysis').flush({ metrics: [{ key: 'average', label: 'Avg', value: 113, unit: 'fps' }] });
    await TestBed.tick();

    expect(store.chips()).toEqual([{ key: 'gpu', label: 'RTX 5090' }]);
    expect(store.metrics()[0].value).toBe(113);
    expect(store.loading()).toBe(false);
  });

  it('reads a record again that was edited while it was being read', async () => {
    const editor = TestBed.inject(RecordEditor);

    library.select('abc');
    await TestBed.tick();
    const detail = http.expectOne('/api/records/abc');

    editor.lastChange.set({ id: 'abc', kind: 'saved' });
    await TestBed.tick();
    detail.flush({ chips: [{ key: 'game', label: 'Old name' }] });
    http.expectOne('/api/records/abc/analysis').flush({ metrics: [] });

    for (let round = 0; round < 3; round++) {
      await new Promise((resolve) => setTimeout(resolve, 0));
      await TestBed.tick();
    }

    http.expectOne('/api/records/abc').flush({ chips: [{ key: 'game', label: 'New name' }] });
    await new Promise((resolve) => setTimeout(resolve, 0));
    await TestBed.tick();
    expect(store.chips()).toEqual([{ key: 'game', label: 'New name' }]);
  });

  it('reads the open record again after it was edited, and leaves another one alone', async () => {
    const editor = TestBed.inject(RecordEditor);

    library.select('abc');
    await TestBed.tick();
    http.expectOne('/api/records/abc').flush({ chips: [{ key: 'game', label: 'Old name' }] });
    http.expectOne('/api/records/abc/analysis').flush({ metrics: [] });
    await TestBed.tick();

    // Edited from the list while another record is open: nothing of this view changed.
    editor.lastChange.set({ id: 'other', kind: 'saved' });
    await TestBed.tick();
    http.expectNone('/api/records/abc');

    // The open one: the title and the chips come from the detail, so the detail is asked again.
    // The numbers are not: nothing "Edit info" changes is something they are computed from.
    editor.lastChange.set({ id: 'abc', kind: 'saved' });
    await TestBed.tick();
    http.expectOne('/api/records/abc').flush({ chips: [{ key: 'game', label: 'New name' }] });
    http.expectNone('/api/records/abc/analysis');
    await TestBed.tick();

    expect(store.chips()).toEqual([{ key: 'game', label: 'New name' }]);
  });

  it('follows the selection to another record', async () => {
    library.select('first');
    await TestBed.tick();
    http.expectOne('/api/records/first').flush({ chips: [] });
    http.expectOne('/api/records/first/analysis').flush({ metrics: [] });
    await TestBed.tick();

    library.select('second');
    await TestBed.tick();

    http.expectOne('/api/records/second').flush({ chips: [] });
    http.expectOne('/api/records/second/analysis').flush({ metrics: [] });
  });

  it('holds nothing when the record cannot be read, rather than throwing', async () => {
    // Reading a resource's value while it is in an error state throws; the view asks for these
    // on every change detection.
    library.select('gone');
    await TestBed.tick();

    http.expectOne('/api/records/gone').flush('missing', { status: 409, statusText: 'Conflict' });
    http.expectOne('/api/records/gone/analysis').flush('missing', { status: 409, statusText: 'Conflict' });
    await TestBed.tick();

    expect(store.detail()).toBeNull();
    expect(store.metrics()).toEqual([]);
    expect(store.pacing()).toBeNull();
  });

  it('asks for the run and the range the location names', async () => {
    library.select('abc');
    store.location.set({ record: 'abc', run: 1, range: { start: 2, end: 8.5 } });
    await TestBed.tick();

    http.expectOne('/api/records/abc').flush({ chips: [] });
    http.expectOne('/api/records/abc/analysis?run=1&start=2&end=8.5').flush({ metrics: [] });

    expect(store.run()).toBe(1);
    expect(store.range()).toEqual({ start: 2, end: 8.5 });
  });

  it('ignores a location written for another record', async () => {
    store.location.set({ record: 'other', run: 2, range: { start: 1, end: 2 } });
    library.select('abc');
    await TestBed.tick();

    http.expectOne('/api/records/abc').flush({ chips: [] });
    http.expectOne('/api/records/abc/analysis').flush({ metrics: [] });

    expect(store.run()).toBeNull();
    expect(store.range()).toBeNull();
  });

  it('keeps the numbers of the open record while the next ones are on their way', async () => {
    library.select('abc');
    await TestBed.tick();
    http.expectOne('/api/records/abc').flush({ chips: [] });
    http.expectOne('/api/records/abc/analysis').flush({ metrics: [{ key: 'average', label: 'Average', value: 140, unit: 'fps' }] });
    await TestBed.tick();

    // What the view does on every change detection; the store keeps what was last read.
    expect(store.metrics()[0].value).toBe(140);

    store.location.set({ record: 'abc', run: null, range: { start: 1, end: 5 } });
    await TestBed.tick();

    expect(store.metrics()[0].value).toBe(140);
    expect(store.refreshing()).toBe(true);

    http.expectOne('/api/records/abc/analysis?start=1&end=5').flush({ metrics: [{ key: 'average', label: 'Average', value: 120, unit: 'fps' }] });
    await TestBed.tick();

    expect(store.metrics()[0].value).toBe(120);
    expect(store.refreshing()).toBe(false);
  });

  it('starts another record from nothing rather than from the numbers of the last one', async () => {
    library.select('abc');
    await TestBed.tick();
    http.expectOne('/api/records/abc').flush({ chips: [] });
    http.expectOne('/api/records/abc/analysis').flush({ metrics: [{ key: 'average', label: 'Average', value: 140, unit: 'fps' }] });
    await TestBed.tick();

    library.select('def');
    await TestBed.tick();

    expect(store.metrics()).toEqual([]);

    http.expectOne('/api/records/def').flush({ chips: [] });
    http.expectOne('/api/records/def/analysis').flush({ metrics: [] });
  });

  it('does not ask again for a location that says the same thing', async () => {
    library.select('abc');
    store.location.set({ record: 'abc', run: null, range: { start: 1, end: 5 } });
    await TestBed.tick();
    http.expectOne('/api/records/abc').flush({ chips: [] });
    http.expectOne('/api/records/abc/analysis?start=1&end=5').flush({ metrics: [] });

    store.location.set({ record: 'abc', run: null, range: { start: 1, end: 5 } });
    await TestBed.tick();

    http.expectNone((request) => request.url.includes('/analysis'));
  });
});
