import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NEVER, Subject } from 'rxjs';

import { BridgeEvent, BridgeEvents } from '../../core/bridge/bridge-events';
import { LiveStream } from '../../data-access/live-stream';
import { CaptureProcessDto, CaptureStatusDto } from '../../data-access/capture-contracts';
import { CaptureStore } from './capture-store';

function status(state: CaptureStatusDto['state'], extra: Partial<CaptureStatusDto> = {}): CaptureStatusDto {
  return {
    state,
    available: true,
    unavailableReason: null,
    source: 'PresentMon 2.5.1',
    target: { processId: 1, processName: 'Game', pinned: false, reason: 'onlyCandidate', detail: null, candidates: 1 },
    captureTimeSeconds: 20,
    elapsedSeconds: null,
    delayRemainingSeconds: null,
    run: null,
    runs: 3,
    asOf: '2026-12-08T16:10:00Z',
    message: null,
    ...extra,
  };
}

function process(id: number, name: string, extra: Partial<CaptureProcessDto> = {}): CaptureProcessDto {
  return {
    processId: id,
    name,
    gameName: null,
    graphicsApi: 'DXGI',
    presentMode: 'Composed: Flip',
    framesPerSecond: 60,
    gpuBusyShare: 0.1,
    idleSeconds: 0,
    hasGeneratedFrames: false,
    recentFrameTimes: [],
    ignored: false,
    isTarget: false,
    ...extra,
  };
}

describe('CaptureStore', () => {
  let store: CaptureStore;
  let http: HttpTestingController;
  let events: Subject<BridgeEvent>;

  beforeEach(() => {
    events = new Subject<BridgeEvent>();

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: BridgeEvents, useValue: { connect: () => undefined, events } },
        { provide: LiveStream, useValue: { topic: () => NEVER } },
      ],
    });

    store = TestBed.inject(CaptureStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  /** Answers what a holder asks for when it takes the store. */
  function answerStart(state: CaptureStatusDto = status('armed')): void {
    http.expectOne('/api/capture/state').flush(state);
    http.expectOne('/api/capture/history').flush(null);
    http.expectOne('/api/capture/settings').flush(null);
    http.expectOne('/api/capture/log').flush([]);
    http.expectOne('/api/capture/processes').flush({ processes: [], target: null, ignoredNames: [], watching: true });
  }

  it('asks nothing until a view holds it, and stops asking when the last one lets go', () => {
    http.expectNone('/api/capture/processes');

    const release = store.acquire();
    const second = store.acquire();
    answerStart();

    release();
    second();

    // Released twice by the same holder changes nothing.
    second();
    http.verify();
    expect(store.state()).toBe('armed');
  });

  it('polls the process list once a second while held', () => {
    vi.useFakeTimers();

    try {
      const release = store.acquire();
      answerStart();

      vi.advanceTimersByTime(1000);
      http.expectOne('/api/capture/processes').flush({ processes: [], target: null, ignoredNames: [], watching: true });

      release();
      vi.advanceTimersByTime(5000);
      http.expectNone('/api/capture/processes');
    } finally {
      vi.useRealTimers();
    }
  });

  it('counts a running capture on from the service\'s last word, up to its capture time', () => {
    const release = store.acquire();
    answerStart(status('capturing', { elapsedSeconds: 10, run: 2 }));

    store.now.set(performance.now() + 2500);
    expect(store.elapsed()).toBeCloseTo(12.5, 1);
    expect(store.progress()).toBeCloseTo(0.625, 2);

    store.now.set(performance.now() + 60_000);
    expect(store.elapsed()).toBe(20);
    release();
  });

  it('counts a delay down', () => {
    const release = store.acquire();
    answerStart(status('delay', { delayRemainingSeconds: 3 }));

    store.now.set(performance.now() + 1000);
    expect(store.delayRemaining()).toBeCloseTo(2, 1);
    expect(store.running()).toBe(true);
    release();
  });

  it('follows the events of the capture', () => {
    const release = store.acquire();
    answerStart();

    events.next({ type: 'capture.statusChanged', version: 1, sequence: 1, timestamp: '', payload: status('processing') });
    http.expectOne('/api/capture/log').flush([{ at: '2026-12-08T16:10:00Z', text: 'Capture stopped', level: 'info' }]);

    expect(store.state()).toBe('processing');
    expect(store.log()).toHaveLength(1);

    events.next({
      type: 'capture.historyChanged',
      version: 1,
      sequence: 2,
      timestamp: '',
      payload: { enabled: true, slots: 3, runs: [], resultSoFar: null, aggregated: null },
    });
    expect(store.history()?.slots).toBe(3);
    release();
  });

  it('shows why a start was refused, in the service\'s words', async () => {
    const release = store.acquire();
    answerStart();

    const started = store.startCapture();
    http
      .expectOne('/api/capture/start')
      .flush({ title: 'The capture did not start.', detail: 'A capture is already running.', status: 409 }, { status: 409, statusText: 'Conflict' });
    await started;

    expect(store.problem()).toBe('A capture is already running.');
    expect(store.busy()).toBe(false);
    release();
  });

  it('sorts the processes into the target, the others and the ignored ones, and filters them', () => {
    const release = store.acquire();
    answerStart();

    store.processes.set({
      processes: [
        process(1, 'Game', { isTarget: true }),
        process(2, 'steamwebhelper'),
        process(3, 'Discord', { ignored: true }),
      ],
      target: null,
      ignoredNames: ['Discord'],
      watching: true,
    });

    expect(store.listedTarget()?.processId).toBe(1);
    expect(store.alsoPresenting().map((p) => p.processId)).toEqual([2]);
    expect(store.ignoredPresenting().map((p) => p.processId)).toEqual([3]);

    store.filter.set('steam');
    expect(store.listedTarget()).toBeNull();
    expect(store.alsoPresenting().map((p) => p.processId)).toEqual([2]);
    release();
  });
});
