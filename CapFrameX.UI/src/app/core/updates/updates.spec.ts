import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { UpdateReleaseDto, UpdateState, UpdatesDto } from '../../data-access/updates';
import { BridgeEvent, BridgeEvents } from '../bridge/bridge-events';
import { Updates } from './updates';

const RELEASE: UpdateReleaseDto = { version: '2.1.0.0', beta: false, releasedAt: null, summary: null, highlights: [], size: 1, older: false };
const now = (state: UpdateState, release: UpdateReleaseDto | null = RELEASE, percent: number | null = null): UpdatesDto => ({
  state, installed: '2.0.0.0', detail: null, release, percent, checkedAt: null, releases: [], serverReachable: true,
});

describe('Updates', () => {
  let events: Subject<BridgeEvent>;
  let http: HttpTestingController;
  let updates: Updates;

  const hear = (payload: UpdatesDto) => events.next({ type: 'updates.changed', version: 1, sequence: 1, timestamp: '', payload });
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  beforeEach(async () => {
    events = new Subject();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: BridgeEvents, useValue: { events, connect: () => undefined } }],
    });
    http = TestBed.inject(HttpTestingController);
    updates = TestBed.inject(Updates);
    TestBed.tick();
    http.expectOne('/api/updates').flush(now('available'));
    await settle();
  });

  it('has news where a newer version waits, and not of an older one or of nothing', () => {
    expect(updates.news()).toBe('2.1.0.0');

    for (const quiet of [now('ready', { ...RELEASE, older: true }), now('downloading'), now('installing'), now('failed'), now('current', null)]) {
      hear(quiet);
      expect(updates.news()).toBeNull();
    }

    hear(now('ready'));
    expect(updates.news()).toBe('2.1.0.0');
  });

  it('does not go back to an answer an event was quicker than', async () => {
    const asked = updates.download('2.1.0.0');
    const request = http.expectOne({ method: 'POST', url: '/api/updates/download' });
    expect(request.request.body).toEqual({ version: '2.1.0.0' });

    hear(now('downloading', RELEASE, 7));
    request.flush(now('downloading', RELEASE, 0));
    await asked;

    expect(updates.current()?.percent).toBe(7);
  });

  it('keeps what it knows when the service refuses', async () => {
    const asked = updates.install('2.1.0.0');
    http.expectOne('/api/updates/install').flush({ detail: 'A capture is running.' }, { status: 409, statusText: 'Conflict' });
    await asked;

    expect(updates.current()?.state).toBe('available');
  });
});
