import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';

import { AggregationPreviewDto } from '../../data-access/aggregation-contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { AggregationStore } from './aggregation-store';

/** The library's choice, as the store reads and changes it. */
class FakeLibrary {
  readonly selectedIds = signal<readonly string[]>([]);
  readonly opened: string[] = [];

  isChosen(id: string): boolean {
    return this.selectedIds().includes(id);
  }

  toggle(id: string): void {
    this.selectedIds.update((ids) => (ids.includes(id) ? ids.filter((candidate) => candidate !== id) : [...ids, id]));
  }

  clearSelection(): void {
    this.selectedIds.set([]);
  }

  /** The store asks for its own choice by scope; here there is one choice, whatever it is called. */
  selection(): { ids: () => readonly string[]; toggle: (id: string) => void; clear: () => void } {
    return { ids: this.selectedIds, toggle: (id) => this.toggle(id), clear: () => this.clearSelection() };
  }

  select(id: string): void {
    this.opened.push(id);
  }
}

function preview(extra: Partial<AggregationPreviewDto> = {}): AggregationPreviewDto {
  return {
    gameName: 'Cyberpunk 2077',
    processName: 'Cyberpunk2077.exe',
    options: { secondMetric: 'p1', thirdMetric: 'p0dot2', relatedMetric: 'second', outlierPercentage: 3 },
    runs: [],
    median: 98.9,
    counted: 4,
    outliers: 1,
    canAggregate: true,
    reason: null,
    result: { average: 140.4, second: 97.3, third: 83.0, runs: 4, frames: 33_702, durationSeconds: 240 },
    withoutOutliers: { average: 141.6, second: 99.0, third: 86.4, runs: 3, frames: 25_488, durationSeconds: 180 },
    ...extra,
  };
}

describe('AggregationStore', () => {
  let store: AggregationStore;
  let library: FakeLibrary;
  let http: HttpTestingController;
  let navigated: string[];

  beforeEach(() => {
    vi.useFakeTimers();
    library = new FakeLibrary();
    navigated = [];

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        AggregationStore,
        { provide: RecordLibraryStore, useValue: library },
        { provide: Router, useValue: { navigateByUrl: async (url: string) => navigated.push(url) } },
      ],
    });

    store = TestBed.inject(AggregationStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  /** Lets the choice settle, so the store asks. */
  async function settle(): Promise<void> {
    TestBed.tick();
    await vi.advanceTimersByTimeAsync(100);
  }

  it('asks nothing while nothing is chosen, and asks once the choice has settled', async () => {
    await settle();
    http.expectNone('/api/aggregation/preview');

    library.selectedIds.set(['a']);
    TestBed.tick();
    library.selectedIds.set(['a', 'b']);
    await settle();

    const request = http.expectOne('/api/aggregation/preview');

    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ recordIds: ['a', 'b'] });
    expect(store.loading()).toBe(true);

    request.flush(preview());

    expect(store.loading()).toBe(false);
    expect(store.preview()?.gameName).toBe('Cyberpunk 2077');
    expect(store.saveBlocked()).toBeNull();
  });

  it('shows the result without the outliers until asked to keep them', async () => {
    library.selectedIds.set(['a', 'b']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush(preview());

    expect(store.result()?.runs).toBe(3);

    store.includeOutliers.set(true);

    expect(store.result()?.runs).toBe(4);
  });

  it('names a changed option in the next question and keeps it in the settings', async () => {
    library.selectedIds.set(['a', 'b']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush(preview());

    store.setOption({ outlierPercentage: 9 });

    const patch = http.expectOne('/api/settings');

    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual({ aggregation: { outlierPercentage: 9 } });
    patch.flush({});

    // The option shows at once, before the service answered.
    expect(store.options().outlierPercentage).toBe(9);

    await settle();

    expect(http.expectOne('/api/aggregation/preview').request.body).toEqual({ recordIds: ['a', 'b'], outlierPercentage: 9 });
  });

  it('cannot save what the service says cannot be aggregated, and says why', async () => {
    library.selectedIds.set(['a']);
    await settle();
    http
      .expectOne('/api/aggregation/preview')
      .flush(preview({ canAggregate: false, reason: 'One capture is chosen.', result: null, withoutOutliers: null }));

    expect(store.saveBlocked()).toBe('One capture is chosen.');

    await store.save();
    http.expectNone('/api/aggregation');
  });

  it('saves the runs shown, and offers to open the new record in Analysis', async () => {
    library.selectedIds.set(['a', 'b']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush(preview());

    const saving = store.save();
    const request = http.expectOne('/api/aggregation');

    expect(request.request.body).toEqual({ recordIds: ['a', 'b'], includeOutliers: false });
    request.flush(
      { record: { id: 'new' }, result: preview().withoutOutliers, includesOutliers: false },
      { status: 201, statusText: 'Created' },
    );
    await saving;

    expect(store.saved()).toMatchObject({ recordId: 'new', fileName: null, problem: null, message: '3 runs aggregated' });

    await store.openInAnalysis('new');

    expect(library.opened).toEqual(['new']);
    expect(navigated).toEqual(['/analysis']);
  });

  it('says that the record is a file, and why, where the database did not take it', async () => {
    library.selectedIds.set(['a', 'b']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush(preview());

    const saving = store.save();
    http.expectOne('/api/aggregation').flush(
      { record: null, result: preview().withoutOutliers, includesOutliers: false, fileName: 'CapFrameX-Game.exe-x.json', problem: 'The drive the database is on is full.' },
      { status: 201, statusText: 'Created' },
    );
    await saving;

    expect(store.saved()).toMatchObject({ recordId: null, fileName: 'CapFrameX-Game.exe-x.json', problem: 'The drive the database is on is full.' });
  });

  it('names the record that holds runs saved before, and puts any other refusal in the service\'s words', async () => {
    library.selectedIds.set(['a', 'b']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush(preview());

    let saving = store.save();
    http
      .expectOne('/api/aggregation')
      .flush({ title: 'These runs are aggregated already.', detail: "These runs are saved already, as 'X'.", recordId: 'old' }, { status: 409, statusText: 'Conflict' });
    await saving;

    expect(store.saved()).toMatchObject({ recordId: 'old', fileName: null, message: "These runs are saved already, as 'X'." });

    saving = store.save();
    http
      .expectOne('/api/aggregation')
      .flush({ title: 'The new record could not be written.', detail: 'The disk is full.' }, { status: 500, statusText: 'Error' });
    await saving;

    expect(store.saveError()).toBe('The disk is full.');
  });

  it('takes a run out of the library\'s choice, and empties it', async () => {
    library.selectedIds.set(['a', 'b', 'c']);

    store.remove('b');

    expect(library.selectedIds()).toEqual(['a', 'c']);

    store.clear();

    expect(library.selectedIds()).toEqual([]);
    await settle();
  });

  it('shows no numbers for a choice the service could not answer', async () => {
    library.selectedIds.set(['a', 'b']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush(preview());

    library.selectedIds.set(['a', 'b', 'c']);
    await settle();
    http.expectOne('/api/aggregation/preview').flush({ title: 'The request could not be read.' }, { status: 400, statusText: 'Bad Request' });

    expect(store.preview()).toBeNull();
    expect(store.error()).toBe('The request could not be read.');
  });
});
