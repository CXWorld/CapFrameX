import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { AppSettingsDto } from '../../data-access/contracts';
import { BridgeEvents } from '../bridge/bridge-events';
import { RUNTIME_CONFIG } from '../config/runtime-config';
import { AppSettings } from './app-settings';

/** The settings with one value to tell them apart by. */
const settings = (theme: string) => ({ appearance: { theme, adaptToDesktop: true } }) as unknown as AppSettingsDto;

describe('AppSettings', () => {
  let http: HttpTestingController;
  let app: AppSettings;
  let events: Subject<{ type: string }>;

  const theme = () => app.settings()?.appearance?.theme;
  const changed = () => events.next({ type: 'settings.changed' });

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await TestBed.tick();
      await new Promise((resolve) => setTimeout(resolve, 0));
    }
  }

  /** The one question that is out. */
  async function question(): Promise<TestRequest> {
    await settle();

    return http.expectOne((request) => request.method === 'GET' && request.url === '/api/settings');
  }

  const change = () => http.expectOne((request) => request.method === 'PATCH' && request.url === '/api/settings');

  beforeEach(async () => {
    events = new Subject();

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
        { provide: BridgeEvents, useValue: { events, connect: () => undefined } },
      ],
    });

    app = TestBed.inject(AppSettings);
    http = TestBed.inject(HttpTestingController);

    (await question()).flush(settings('light'));
    await settle();
  });

  afterEach(async () => {
    await settle();
    http.verify();
  });

  it('shows the last of two changes that come close together', async () => {
    changed();
    const first = await question();

    // The service has answered already when the second one happens.
    changed();
    first.flush(settings('dark'));

    (await question()).flush(settings('system'));
    await settle();
    expect(theme()).toBe('system');
  });

  it('asks once more after its own change where another came meanwhile', async () => {
    const saved = app.save({ appearance: { theme: 'dark' } });

    // Ours, and that of another window right behind it.
    changed();
    changed();
    await settle();
    http.expectNone((request) => request.method === 'GET');

    change().flush(settings('dark'));
    await saved;
    expect(theme()).toBe('dark');

    (await question()).flush(settings('system'));
    await settle();
    expect(theme()).toBe('system');
  });

  it('is saving until the last of several changes is through', async () => {
    const first = app.save({ appearance: { theme: 'dark' } });
    const one = change();
    const second = app.save({ appearance: { theme: 'light' } });
    const two = change();

    one.flush(settings('dark'));
    await first;
    expect(app.saving()).toBe(true);

    two.flush({ title: 'no' }, { status: 400, statusText: 'Bad Request' });
    await expect(second).rejects.toBeTruthy();
    expect(app.saving()).toBe(false);
    expect(theme()).toBe('dark');
  });
});
