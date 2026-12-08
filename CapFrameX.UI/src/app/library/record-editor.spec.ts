import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../core/config/runtime-config';
import { RecordSummaryDto } from '../data-access/contracts';
import { RecordEditor } from './record-editor';
import { RecordLibraryStore } from './record-library-store';

/** jsdom has no EventSource, and the store opens the event stream when it is created. */
class FakeEventSource {
  close(): void {
    // Nothing to close.
  }
}

const RECORDS: RecordSummaryDto[] = ['r0', 'r1', 'r2'].map((id) => ({
  id,
  name: id,
  gameName: 'Doom',
  createdAt: '2026-12-08T10:00:00Z',
  durationSeconds: 60,
  runCount: 1,
  frameCount: 6000,
  sparkline: [],
  hasPcLatency: false,
  hasDisplayChange: false,
}));

function detail(summary: RecordSummaryDto, comment: string | null) {
  return {
    summary: { ...summary, comment },
    info: { gameName: summary.gameName, comment, processor: 'Core Ultra 9 285K', gpu: 'RTX 5090', systemRam: '32 GB' },
    runs: [],
    chips: [],
    source: { indexVersion: 2 },
  };
}

describe('RecordEditor', () => {
  let editor: RecordEditor;
  let store: RecordLibraryStore;
  let http: HttpTestingController;

  beforeEach(async () => {
    (globalThis as { EventSource?: unknown }).EventSource = FakeEventSource;

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
      ],
    });

    editor = TestBed.inject(RecordEditor);
    store = TestBed.inject(RecordLibraryStore);
    http = TestBed.inject(HttpTestingController);

    await TestBed.tick();
    http.expectOne((request) => request.url === '/api/records').flush({ records: RECORDS, total: 3 });
    await TestBed.tick();
  });

  afterEach(() => {
    document.querySelectorAll('.cdk-overlay-container').forEach((container) => (container.innerHTML = ''));
    http.verify();
  });

  /** Lets the dialogs render: they live outside any test fixture. */
  async function settle(): Promise<void> {
    TestBed.inject(ApplicationRef).tick();
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.inject(ApplicationRef).tick();
  }

  function button(name: string): HTMLButtonElement {
    const found = [...document.querySelectorAll<HTMLButtonElement>('.cdk-overlay-container button')].filter(
      (candidate) => candidate.textContent?.trim() === name,
    );

    return found.at(-1)!;
  }

  it('sends only the fields that changed, and the list shows the result at once', async () => {
    const outcome = editor.edit('r1');

    await settle();
    http.expectOne('/api/records/r1').flush(detail(RECORDS[1], null));
    await settle();

    const comment = document.querySelector<HTMLTextAreaElement>('cx-record-edit-dialog textarea')!;

    comment.value = '  RT Overdrive  ';
    comment.dispatchEvent(new Event('input'));
    await settle();

    document.querySelector('cx-record-edit-dialog form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle();

    const patch = http.expectOne((request) => request.method === 'PATCH');

    expect(patch.request.url).toBe('/api/records/r1');
    expect(patch.request.body).toEqual({ comment: 'RT Overdrive' });

    patch.flush(detail(RECORDS[1], 'RT Overdrive'));

    expect(await outcome).toBe('saved');
    expect(store.records()[1].comment).toBe('RT Overdrive');
    expect(editor.lastChange()?.id).toBe('r1');
    expect(editor.lastChange()?.kind).toBe('saved');
    expect(editor.lastChange()?.detail?.summary.comment).toBe('RT Overdrive');
  });

  it('deletes only after the question is answered with Delete', async () => {
    const declined = editor.remove('r2');

    await settle();
    button('Cancel').click();

    expect(await declined).toBe(false);
    http.expectNone((request) => request.method === 'DELETE');

    const accepted = editor.remove('r2');

    await settle();
    button('Delete').click();
    await settle();

    http.expectOne((request) => request.method === 'DELETE' && request.url === '/api/records/r2').flush(null, {
      status: 204,
      statusText: 'No Content',
    });

    expect(await accepted).toBe(true);
    expect(store.records().map((record) => record.id)).toEqual(['r0', 'r1']);
    expect(editor.lastChange()).toEqual({ id: 'r2', kind: 'deleted' });
  });
});

