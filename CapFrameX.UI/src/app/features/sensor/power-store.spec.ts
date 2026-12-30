import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { BridgeEvent, BridgeEvents } from '../../core/bridge/bridge-events';
import { RUNTIME_CONFIG } from '../../core/config/runtime-config';
import { ServiceStatus } from '../../core/service/service-status';
import { AppSettings } from '../../core/settings/app-settings';
import { PowerMeterDto, PowerSettingsDto, PowerStatusDto } from '../../data-access/power';
import { atTimes, fittingSample, powerCharts, powerNumber } from './power-model';
import { PowerStore } from './power-store';

const POWENETICS: PowerMeterDto = {
  id: 'powenetics',
  name: 'Powenetics v2',
  available: true,
  needsPort: true,
  ports: ['COM3', 'COM5'],
  sampleMs: [1, 2, 5, 10, 20, 50],
  defaultSampleMs: 1,
};

const BENCHLAB: PowerMeterDto = { id: 'benchlab', name: 'BENCHLAB', available: true, needsPort: false, ports: [], sampleMs: [25, 50, 100], defaultSampleMs: 100 };

const OFF: PowerStatusDto = { state: 'off', meters: [POWENETICS, BENCHLAB] };
const MEASURING: PowerStatusDto = { ...OFF, state: 'measuring', meter: 'powenetics', port: 'COM5', sampleMs: 1, deviceRate: 979, lost: 0 };

describe('PowerStore', () => {
  let http: HttpTestingController;
  let injector: EnvironmentInjector;
  let store: PowerStore;
  const events = new Subject<BridgeEvent>();
  const online = signal(true);
  const power = signal<PowerSettingsDto>({ logWithCaptures: true, automatic: false });
  const save = vi.fn(() => Promise.resolve());

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await TestBed.tick();
      await new Promise((resolve) => setTimeout(resolve, 0));
    }
  }

  beforeEach(async () => {
    online.set(true);
    power.set({ logWithCaptures: true, automatic: false });
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
        { provide: ServiceStatus, useValue: { online } },
        { provide: BridgeEvents, useValue: { events, connect: () => undefined } },
        { provide: AppSettings, useValue: { settings: () => ({ power: power() }), save } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    injector = createEnvironmentInjector([PowerStore], TestBed.inject(EnvironmentInjector));
    store = injector.get(PowerStore);
    expect(store.obstacle()).toBe('Asking the service…');
    await settle();
    http.expectOne('/api/power').flush(OFF);
    await settle();
  });

  afterEach(() => TestBed.resetTestingModule());

  it('starts the device that is chosen, reads it while it measures, and lets go with the tab', async () => {
    expect(store.meter()?.id).toBe('powenetics');
    expect(store.obstacle()).toBe('Choose the serial port the device is at.');

    store.choosePort('COM5');
    expect(store.obstacle()).toBeNull();
    http.expectNone('/api/power/readings?seconds=30');

    void store.start();
    const start = http.expectOne('/api/power/start');
    expect(start.request.body).toEqual({ meter: 'powenetics', port: 'COM5' });
    expect(store.busy()).toBe(true);
    start.flush(MEASURING);
    await settle();
    expect(store.busy()).toBe(false);

    http.expectOne((request) => request.url === '/api/power/readings' && request.params.get('seconds') === '30').flush({ state: 'measuring', times: [1] });
    expect(store.readings()?.times).toEqual([1]);

    // Another window asks anew; a tab that is closed asks no more, and stops nothing.
    store.windowSeconds.set(120);
    await settle();
    http.expectOne((request) => request.params.get('seconds') === '120');
    injector.destroy();
    http.expectNone('/api/power/stop');
  });

  it('says why a device does not measure, whoever finds out', async () => {
    store.choosePort('COM5');
    void store.start();
    http.expectOne('/api/power/start').flush({ title: 'No power is measured.', detail: 'Nothing at COM5 answers like a Powenetics v2.' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(store.problem()).toBe('Nothing at COM5 answers like a Powenetics v2.');
    http.expectOne('/api/power').flush(OFF);

    // Choosing another one makes that old.
    store.chooseMeter('benchlab');
    expect(store.problem()).toBeNull();
    expect(store.obstacle()).toBeNull();
    expect(store.sampleMs()).toBe(100);

    // One that is pulled out is announced.
    events.next({ type: 'power.changed', version: 1, sequence: 1, timestamp: '', payload: { ...MEASURING, state: 'failed', problem: 'The connection to the device was lost.' } });
    expect(store.problem()).toBe('The connection to the device was lost.');
    expect(store.measuring()).toBe(false);
  });

  it('takes the device and the port of the last time, and the only port without asking', () => {
    power.set({ meter: 'powenetics', port: 'COM3', sampleMs: 12, logWithCaptures: true, automatic: false });
    expect(store.port()).toBe('COM3');
    expect(store.sampleMs()).toBe(10);

    // It is not there today.
    events.next({ type: 'power.changed', version: 1, sequence: 1, timestamp: '', payload: { ...OFF, meters: [{ ...POWENETICS, ports: ['COM9'] }] } });
    expect(store.port()).toBe('COM9');
    events.next({ type: 'power.changed', version: 1, sequence: 1, timestamp: '', payload: { ...OFF, meters: [{ ...POWENETICS, ports: [] }] } });
    expect(store.obstacle()).toBe('No serial port found. Connect the device and look again.');
    events.next({ type: 'power.changed', version: 1, sequence: 1, timestamp: '', payload: { ...OFF, meters: [{ ...BENCHLAB, available: false, reason: 'It is missing.' }] } });
    expect(store.obstacle()).toBe('It is missing.');
  });

  it('asks again when a service that was gone is back', async () => {
    online.set(false);
    await settle();
    http.expectNone('/api/power');
    online.set(true);
    await settle();
    http.expectOne('/api/power').flush(OFF);
  });
});

describe('the power of a capture', () => {
  it('puts the sensor beside what was measured, at the same times', () => {
    const curves = [
      { key: 'gpu' as const, measured: true, times: [0, 0.5, 1, 1.5, 2], watts: [300, 310, 320, 330, 340] },
      { key: 'system' as const, measured: true, times: [0, 2], watts: [500, 510] },
      { key: 'gpu' as const, measured: false, times: [0.5, 1.5], watts: [200, 220] },
      { key: 'cpu' as const, measured: false, times: [0, 2], watts: [100, 100] },
    ];
    const charts = powerCharts(curves);

    // The processor was not measured; its sensor is in the table below.
    expect(charts.map((chart) => [chart.title, chart.lines.map((line) => line.label)])).toEqual([
      ['GPU power', ['Measured', 'Sensor']],
      ['System power', ['Measured']],
    ]);
    expect(charts[0].lines[1].values).toEqual([null, 200, 210, 220, null]);
    expect([charts[0].seconds, charts[0].times.at(-1)]).toEqual([2, 2000]);
    expect(powerCharts([])).toEqual([]);
    expect(atTimes({ key: 'gpu', measured: false, times: [], watts: [] }, [0, 1])).toEqual([null, null]);
  });

  it('writes numbers with their unit and a dash for none', () => {
    expect([powerNumber(12.054, 2, 'V'), powerNumber(null, 2, 'V'), powerNumber(0, 1)]).toEqual(['12.05 V', '—', '0.0']);
    expect([fittingSample(BENCHLAB, 1), fittingSample(BENCHLAB, 70), fittingSample(BENCHLAB, null)]).toEqual([25, 50, 100]);
  });
});
