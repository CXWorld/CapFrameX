import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { ErrorSurface } from '../core/http/error-surface';
import { RecordExport } from './record-export';

// jsdom's has none.
Blob.prototype.text ??= function (this: Blob) {
  return new Promise((done) => {
    const reader = new FileReader();

    reader.onload = () => done(String(reader.result));
    reader.readAsText(this);
  });
};

const ZIP = (end: string) => new Blob([new Uint8Array(3000), end]);

describe('RecordExport', () => {
  let exports: RecordExport;
  let http: HttpTestingController;
  let errors: ErrorSurface;
  let saved: string[];

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()] });
    exports = TestBed.inject(RecordExport);
    http = TestBed.inject(HttpTestingController);
    errors = TestBed.inject(ErrorSurface);
    saved = [];

    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      saved.push(this.download);
    });
    URL.createObjectURL = () => 'blob:x';
    URL.revokeObjectURL = () => undefined;
  });

  afterEach(() => {
    http.verify();
    delete window.cxHost;
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  const settle = () => new Promise((done) => setTimeout(done, 0));

  it('saves one capture under the name the service gives it', async () => {
    const done = exports.one('r1', 'list');

    expect([exports.running(), exports.messageIn('list'), exports.messageIn('settings')]).toEqual([true, 'Preparing…', '']);
    http.expectOne('/api/records/r1/file').flush(new Blob(['{}']), {
      headers: { 'Content-Disposition': "attachment; filename=\"CapFrameX-_.json\"; filename*=UTF-8''CapFrameX-Sp%C3%A4t.json" },
    });
    await done;

    expect(saved).toEqual(['CapFrameX-Spät.json']);
    expect([exports.running(), exports.messageIn('list')]).toEqual([false, 'Saved CapFrameX-Spät.json']);
  });

  it('asks for all captures by naming none, for several by their ids, and for a single one by its file', async () => {
    const all = exports.several(null, 'settings');
    const first = http.expectOne('/api/records/export');
    expect(first.request.body).toEqual({});
    first.flush(ZIP('CapFrameX export: 306 of 306'), { headers: { 'Content-Disposition': 'attachment; filename=CapFrameX-captures-2026-12-25T160000.zip' } });
    await all;

    const some = exports.several(['a', 'b'], 'list');
    const second = http.expectOne('/api/records/export');
    expect(second.request.body).toEqual({ ids: ['a', 'b'] });
    second.flush(ZIP('CapFrameX export: 2 of 2'));
    await some;

    const one = exports.several(['a'], 'list');
    http.expectOne('/api/records/a/file').flush(new Blob(['{}']));
    await one;

    expect(saved).toEqual(['CapFrameX-captures-2026-12-25T160000.zip', 'CapFrameX-captures.zip', 'capture.json']);
  });

  it('says how many could not be read, and saves nothing where none could', async () => {
    const some = exports.several(null, 'list');
    http.expectOne('/api/records/export').flush(ZIP('CapFrameX export: 9 of 12'));
    await some;
    expect(exports.messageIn('list')).toBe('Saved CapFrameX-captures.zip. 3 captures could not be read; the archive names them.');

    const none = exports.several(null, 'list');
    http.expectOne('/api/records/export').flush(ZIP('CapFrameX export: 0 of 12'));
    await none;
    expect(saved.length).toBe(1);
    expect(exports.messageIn('list')).toBe('');
    expect(errors.errors()[0]).toMatchObject({ title: 'The export failed.', detail: 'None of the 12 captures could be read.' });
  });

  it('takes no archive that broke off for a whole one', async () => {
    const done = exports.several(null, 'list');
    http.expectOne('/api/records/export').flush(ZIP('CapFrameX expo'));
    await done;

    expect(saved).toEqual([]);
    expect(errors.errors()[0]).toMatchObject({ detail: 'The service broke it off. Nothing was saved.' });
    expect(exports.running()).toBe(false);
  });

  it('says why the service refuses, which comes as a file too', async () => {
    const done = exports.several(null, 'list');
    http
      .expectOne('/api/records/export')
      .flush(new Blob([JSON.stringify({ title: 'There is nothing to export.', detail: 'There are no captures yet.', status: 404 })]), { status: 404, statusText: 'Not Found' });
    await done;

    expect(errors.errors()[0]).toMatchObject({ title: 'There is nothing to export.', detail: 'There are no captures yet.', status: 404 });
  });

  it('says nothing while the dialog of the desktop is open, nor when the user closes it', async () => {
    let tell: (answer: string) => void = () => undefined;
    window.cxHost = { files: { saved: () => new Promise((done) => (tell = done)) } };

    const done = exports.one('r1', 'analysis');
    http.expectOne('/api/records/r1/file').flush(new Blob(['{}']));
    await settle();
    expect([exports.messageIn('analysis'), exports.running()]).toEqual(['', true]);

    // A second one meanwhile is not begun: there is one dialog.
    await exports.one('r2', 'analysis');

    tell('cancelled');
    await done;
    expect([exports.messageIn('analysis'), exports.running(), errors.errors().length]).toEqual(['', false, 0]);
  });

  it('takes its words back after a while', async () => {
    vi.useFakeTimers();
    const done = exports.one('r1', 'list');
    http.expectOne('/api/records/r1/file').flush(new Blob(['{}']));
    await vi.advanceTimersByTimeAsync(0);
    await done;
    expect(exports.messageIn('list')).toBe('Saved capture.json');

    await vi.advanceTimersByTimeAsync(RecordExport.ShownMs);
    expect(exports.messageIn('list')).toBe('');
  });
});
