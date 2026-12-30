import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector, provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../../core/config/runtime-config';
import { SensorSnapshotDto, SensorsResponse } from '../../data-access/sensor-contracts';
import { SensorSeries, SensorStore, appendTo } from './sensor-store';

/** An event stream that delivers like a browser's: a named event to the listeners of its name. */
class FakeEventSource {
  static last: FakeEventSource | null = null;

  onopen: (() => void) | null = null;
  onmessage: ((event: MessageEvent<string>) => void) | null = null;
  onerror: (() => void) | null = null;

  private readonly listeners = new Map<string, ((event: MessageEvent<string>) => void)[]>();

  constructor() {
    FakeEventSource.last = this;
  }

  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void {
    this.listeners.set(type, [...(this.listeners.get(type) ?? []), listener]);
  }

  close(): void {
    // Nothing to close.
  }

  deliver(type: string, payload: unknown): void {
    const event = new MessageEvent<string>(type, { data: JSON.stringify({ type, version: 1, sequence: 1, timestamp: '', payload }) });

    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
  }
}

const CATALOG: SensorsResponse = {
  telemetry: { state: 'available' },
  lowLevel: { state: 'available' },
  source: 'Test source',
  pollingIntervalMs: 250,
  devices: [
    {
      id: 'gpu',
      name: 'RTX 5090',
      kind: 'gpu',
      sensors: [
        { id: 'temp', name: 'GPU Core', type: 'temperature', unit: '°C', metricKey: 'gpu.temp', logged: true, loggedByDefault: true },
        { id: 'fan', name: 'GPU Fan', type: 'fan', unit: 'RPM', metricKey: null, logged: false, loggedByDefault: false },
      ],
    },
  ],
};

function snapshot(timestamp: string, temperature: number, seconds = 120): SensorSnapshotDto {
  return {
    timestamp,
    intervalMs: 250,
    values: [
      { id: 'temp', value: temperature },
      { id: 'fan', value: 1640 },
    ],
    windows: [{ seconds, statistics: [{ id: 'temp', minimum: 60, average: 65.5, maximum: 71 }] }],
  };
}

describe('SensorStore', () => {
  let http: HttpTestingController;
  let injector: EnvironmentInjector;
  let store: SensorStore;

  /** Lets requests go out and answers come in. */
  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await TestBed.tick();
      await new Promise((resolve) => setTimeout(resolve, 0));
    }
  }

  /** The status light asks on a timer of its own; online is what starts the view. */
  function online(): void {
    for (const request of http.match((candidate) => candidate.url === '/api/health')) {
      request.flush({ status: 'Healthy' });
    }
  }

  /** Opens the view: the service is up, the catalogue and the lease are answered. */
  async function open(catalog: SensorsResponse = CATALOG): Promise<void> {
    await settle();
    online();
    await settle();
    http.expectOne('/api/sensors').flush(catalog);
    await settle();
  }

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

    http = TestBed.inject(HttpTestingController);

    // The view provides the store; an injector of its own stands in for the view, so closing the
    // view is destroying it while the HTTP test controller lives on.
    injector = createEnvironmentInjector([SensorStore], TestBed.inject(EnvironmentInjector));
    store = injector.get(SensorStore);
  });

  afterEach(() => {
    online();
    TestBed.resetTestingModule();
  });

  it('takes a lease when the view opens and lets go of it when the view closes', async () => {
    await open();

    const lease = http.expectOne((request) => request.method === 'POST' && request.url === '/api/sensors/leases');
    expect(lease.request.body).toEqual({ windowSeconds: 120 });
    lease.flush({ id: 'L1', expiresInMs: 30000, windowSeconds: 120, sensorCount: 2 });
    await settle();

    // The charts start from what the service already read.
    const history = http.expectOne((request) => request.url === '/api/sensors/history');
    expect(history.request.params.getAll('ids')).toEqual(['temp']);
    history.flush({ times: [1000], series: [{ id: 'temp', values: [60] }] });
    await settle();

    expect(store.live()).toBe(true);
    expect(store.series().times).toEqual([1000]);

    injector.destroy();

    const release = http.expectOne((request) => request.method === 'DELETE');
    expect(release.request.url).toBe('/api/sensors/leases/L1');
    release.flush(null);
  });

  it('shows what a snapshot brings: the values, the statistics of its window, the charted series', async () => {
    await open();
    http.expectOne((request) => request.url === '/api/sensors/leases').flush({ id: 'L1', expiresInMs: 30000, windowSeconds: 120, sensorCount: 2 });
    await settle();
    http.expectOne((request) => request.url === '/api/sensors/history').flush({ times: [], series: [] });
    await settle();

    FakeEventSource.last!.deliver('sensors.snapshot', snapshot('2026-12-08T12:00:00Z', 71));
    // A snapshot for another view's window carries no statistics for this one.
    FakeEventSource.last!.deliver('sensors.snapshot', { ...snapshot('2026-12-08T12:00:00.250Z', 72, 30) });

    expect(store.valueOf('temp')).toBe(72);
    expect(store.valueOf('fan')).toBe(1640);
    expect(store.statisticsOf('temp')).toEqual({ minimum: 60, average: 65.5, maximum: 71 });
    expect(store.series().values.get('temp')).toEqual([71, 72]);

    // Only what a tile or a chart draws is kept as a series.
    expect(store.series().values.has('fan')).toBe(false);

    injector.destroy();
    http.expectOne((request) => request.method === 'DELETE').flush(null);
  });

  it('keeps the statistics of the old window until those of the new one come', async () => {
    await open();
    http.expectOne((request) => request.url === '/api/sensors/leases').flush({ id: 'L1', expiresInMs: 30000, windowSeconds: 120, sensorCount: 2 });
    await settle();
    http.expectOne((request) => request.url === '/api/sensors/history').flush({ times: [], series: [] });
    await settle();
    FakeEventSource.last!.deliver('sensors.snapshot', snapshot('2026-12-08T12:00:00Z', 71));

    void store.setWindow(600);
    await settle();
    http.expectOne((request) => request.method === 'PUT').flush({ id: 'L1', expiresInMs: 30000, windowSeconds: 600, sensorCount: 2 });
    await settle();
    http.expectOne((request) => request.url === '/api/sensors/history').flush({ times: [], series: [] });
    await settle();

    expect(store.statisticsOf('temp')).toEqual({ minimum: 60, average: 65.5, maximum: 71 });

    const next = snapshot('2026-12-08T12:00:01Z', 72, 600);
    FakeEventSource.last!.deliver('sensors.snapshot', {
      ...next,
      windows: [{ seconds: 600, statistics: [{ id: 'temp', minimum: 40, average: 55, maximum: 80 }] }],
    });

    expect(store.statisticsOf('temp')).toEqual({ minimum: 40, average: 55, maximum: 80 });

    injector.destroy();
    http.expectOne((request) => request.method === 'DELETE').flush(null);
  });

  it('lets go of the lease on a tab without live values and takes a new one back on the live tab', async () => {
    await open();
    http.expectOne((request) => request.url === '/api/sensors/leases').flush({ id: 'L1', expiresInMs: 30000, windowSeconds: 120, sensorCount: 2 });
    await settle();
    http.expectOne((request) => request.url === '/api/sensors/history').flush({ times: [], series: [] });
    await settle();

    void store.setLive(false);
    await settle();

    expect(http.expectOne((request) => request.method === 'DELETE').request.url).toBe('/api/sensors/leases/L1');
    expect(store.live()).toBe(false);

    void store.setLive(true);
    await settle();

    http.expectOne((request) => request.method === 'POST').flush({ id: 'L2', expiresInMs: 30000, windowSeconds: 120, sensorCount: 2 });
    await settle();
    http.expectOne((request) => request.url === '/api/sensors/history').flush({ times: [], series: [] });
    await settle();

    expect(store.live()).toBe(true);

    injector.destroy();
    expect(http.expectOne((request) => request.method === 'DELETE').request.url).toBe('/api/sensors/leases/L2');
  });

  it('takes no lease and says why where the machine cannot read sensors', async () => {
    await open({ ...CATALOG, telemetry: { state: 'unavailable', reason: 'PawnIO is not installed.' }, devices: [] });

    http.expectNone((request) => request.url === '/api/sensors/leases');
    expect(store.live()).toBe(false);
    expect(store.liveError()).toBe('PawnIO is not installed.');

    // A snapshot of another window's lease is not shown here.
    FakeEventSource.last!.deliver('sensors.snapshot', snapshot('2026-12-08T12:00:00Z', 71));
    expect(store.valueOf('temp')).toBeNull();

    injector.destroy();
    http.expectNone((request) => request.method === 'DELETE');
  });

  it('changes the selection of a whole device to its defaults, or to everything where it has none', async () => {
    await open({ ...CATALOG, telemetry: { state: 'unavailable', reason: 'off' } });

    void store.setDeviceLogged(CATALOG.devices[0], true);
    await settle();

    const change = http.expectOne((request) => request.method === 'PATCH');
    expect(change.request.body).toEqual({ logged: { temp: true, fan: false } });
    change.flush(CATALOG);
    await settle();

    const noDefaults = { ...CATALOG.devices[0], sensors: CATALOG.devices[0].sensors.map((item) => ({ ...item, loggedByDefault: false })) };
    void store.setDeviceLogged(noDefaults, true);
    await settle();

    expect(http.expectOne((request) => request.method === 'PATCH').request.body).toEqual({ logged: { temp: true, fan: true } });
  });
});

describe('appendTo', () => {
  it('keeps the window and drops a snapshot that is not newer than the last point', () => {
    let series: SensorSeries = { times: [0, 60_000, 120_000], values: new Map([['a', [1, 2, 3]]]) };

    series = appendTo(series, 150_000, new Map([['a', 4], ['b', 9]]), 120);

    expect(series.times).toEqual([60_000, 120_000, 150_000]);
    expect(series.values.get('a')).toEqual([2, 3, 4]);
    expect(series.values.get('b')).toEqual([null, null, 9]);
    expect(appendTo(series, 150_000, new Map([['a', 5]]), 120)).toBe(series);
  });
});
