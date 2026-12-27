import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { NEVER, Subject } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { LiveStream } from '../../data-access/live-stream';
import { CapturePanel } from './capture-panel';

// What a browser has and jsdom does not, before anything is imported: uPlot asks for the device
// pixel ratio's media query as it loads, and the live chart watches its size.
vi.hoisted(() => {
  globalThis.matchMedia ??= ((query: string) =>
    ({ matches: false, media: query, addEventListener: () => undefined, removeEventListener: () => undefined }) as unknown as MediaQueryList);
  globalThis.ResizeObserver ??= class {
    observe = () => undefined;
    disconnect = () => undefined;
    unobserve = () => undefined;
  } as unknown as typeof ResizeObserver;
});

describe('CapturePanel', () => {
  beforeEach(() => {

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: BridgeEvents, useValue: { connect: () => undefined, events: new Subject() } },
        { provide: LiveStream, useValue: { topic: () => NEVER } },
      ],
    });
  });

  afterEach(() => TestBed.resetTestingModule());

  it('stands alone: it takes the capture store itself and shows the target, the button, three settings and the runs', async () => {
    const fixture = TestBed.createComponent(CapturePanel);
    const http = TestBed.inject(HttpTestingController);

    http.expectOne('/api/capture/state').flush({
      state: 'armed',
      available: true,
      unavailableReason: null,
      source: 'PresentMon 2.5.1',
      target: { processId: 7, processName: 'Game', pinned: false, reason: 'onlyCandidate', detail: null, candidates: 1 },
      captureTimeSeconds: 20,
      elapsedSeconds: null,
      delayRemainingSeconds: null,
      run: null,
      runs: 3,
      asOf: '2026-12-08T16:10:00Z',
      message: null,
    });
    http.expectOne('/api/capture/history').flush({
      enabled: true,
      slots: 3,
      secondMetric: 'p1',
      thirdMetric: 'p0dot2',
      relatedMetric: 'second',
      outlierPercentage: 3,
      aggregate: false,
      runs: [{ index: 1, capturedAt: '2026-12-08T16:10:02Z', processName: 'Game', durationSeconds: 20, frameCount: 2800, average: 141.2, second: 98.7, third: 86.1, deviationPercent: null, outlier: false, fileName: null }],
      resultSoFar: null,
      aggregated: null,
      aggregatedFileName: null,
    });
    http.expectOne('/api/capture/settings').flush({
      hotkey: 'F11',
      resetHistoryHotkey: 'Alt+R',
      captureTimeSeconds: 20,
      startDelaySeconds: 0,
      hotkeySound: 'voice',
      hotkeySoundVolume: 25,
      hideOverlayWhileCapturing: true,
      logSensors: true,
      useRunHistory: true,
      historyRuns: 3,
      secondMetric: 'p1',
      thirdMetric: 'p0dot2',
      aggregate: false,
      saveAggregationOnly: true,
      outlierHandling: 'replace',
      outlierPercentage: 3,
      relatedMetric: 'second',
    });
    http.expectOne('/api/capture/log').flush([]);
    http.expectOne('/api/capture/processes').flush({ processes: [], target: null, ignoredNames: [], watching: true });

    // Not whenStable: the store polls the process list once a second, and a poll is always pending.
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('.target')?.textContent).toContain('Game');
    expect(element.querySelector('.go')?.textContent).toContain('Start capture');
    expect(element.querySelectorAll('cx-capture-settings input[type="number"], cx-capture-settings input[type="text"]')).toHaveLength(3);
    expect(element.querySelector('cx-capture-history')?.textContent).toContain('141.2');
    expect(element.querySelector('a')?.getAttribute('href')).toBe('/analysis');

    // Left empty, a field keeps what it had: 0 would record until stopped.
    const time = element.querySelector<HTMLInputElement>('input[aria-label^="Capture time"]')!;
    time.value = '';
    time.dispatchEvent(new Event('change'));
    expect(time.value).toBe('20');
    http.expectNone((request) => request.method !== 'GET');

    time.value = '30';
    time.dispatchEvent(new Event('change'));
    expect(http.expectOne((request) => request.method !== 'GET').request.body).toEqual({ captureTimeSeconds: 30 });

    fixture.destroy();
  });
});
