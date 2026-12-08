import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../core/config/runtime-config';
import { ImportOffer } from './import-offer';

/** jsdom has no EventSource, and the library store opens the event stream when it is created. */
class FakeEventSource {
  close(): void {
    // Nothing to close.
  }
}

describe('ImportOffer', () => {
  let offer: ImportOffer;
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

    offer = TestBed.inject(ImportOffer);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    // The library asks for its list on its own; that is not what these tests are about.
    http
      .match((request) => request.url === '/api/records')
      .filter((request) => !request.cancelled)
      .forEach((request) => request.flush({ records: [], total: 0 }));
    http.verify();
  });

  async function suggest(offered: boolean): Promise<void> {
    offer.watch();
    await TestBed.tick();

    http.expectOne('/api/records/import/sources').flush({
      sources: [
        { path: 'C:/captures', origin: 'CapFrameX 1.x captures', captureCount: 20 },
        { path: 'E:/gone', origin: 'CapFrameX 1.x observed folder', captureCount: 5 },
      ],
      offered,
    });
    await TestBed.tick();
  }

  it('asks nothing until the list appears', async () => {
    await TestBed.tick();

    http.expectNone('/api/records/import/sources');
    expect(offer.shown()).toBe(false);
  });

  it('is shown while the user was not asked, and not once they were', async () => {
    await suggest(false);
    expect(offer.shown()).toBe(true);

    offer.reopen();
    offer.dismiss();
    expect(offer.shown()).toBe(true);
  });

  it('counts a folder the service refused as failed, with its reason, and goes on with the next', async () => {
    await suggest(false);

    const done = offer.accept();

    expect(offer.importing()).toBe(true);
    expect(offer.shown()).toBe(false);

    http.expectOne((request) => request.method === 'POST' && request.body.path === 'C:/captures').flush({
      imported: 18,
      alreadyKnown: 2,
      failed: 0,
      total: 20,
      errors: [],
    });
    await TestBed.tick();

    http.expectOne((request) => request.method === 'POST' && request.body.path === 'E:/gone').flush(
      { title: 'Nothing could be imported.', detail: 'The folder does not exist.', status: 400 },
      { status: 400, statusText: 'Bad Request' },
    );

    await done;

    expect(offer.result()).toEqual({
      imported: 18,
      alreadyKnown: 2,
      failed: 5,
      errors: ['Nothing could be imported. The folder does not exist.'],
    });

    // Asked again after the import, which the service now answers as offered.
    await TestBed.tick();
    http.expectOne('/api/records/import/sources').flush({ sources: [], offered: true });
    await TestBed.tick();

    // The import reached the library, which reads its list again.
    expect(http.match((request) => request.url === '/api/records').length).toBeGreaterThan(0);
  });
});
