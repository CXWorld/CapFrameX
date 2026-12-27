import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { RUNTIME_CONFIG } from '../../core/config/runtime-config';
import { AppSettings } from '../../core/settings/app-settings';
import { AppSettingsDto, AppSettingsPatch } from '../../data-access/contracts';
import { ReportColumnDto, ReportResponse, ReportSettingsDto } from '../../data-access/report-contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { ReportStore } from './report-store';

function column(key: string, kind: ReportColumnDto['kind'] = 'number'): ReportColumnDto {
  return { key, name: key, label: `${key} label`, group: 'frameRate', kind, unit: null, digits: kind === 'number' ? 1 : null, description: '' };
}

const COLUMNS = [column('game', 'text'), column('comment', 'text'), column('average'), column('p1'), column('cpuPower')];

function report(ids: readonly string[]): ReportResponse {
  return {
    columns: COLUMNS,
    rows: ids.map((id, index) => ({
      id,
      values: { game: `Game ${id}`, comment: null, average: 100 + index * 10, p1: 70 - index, cpuPower: index === 1 ? null : 118.4 },
    })),
    average: ids.length > 1 ? { average: 105, p1: 69.5, cpuPower: null } : null,
  };
}

/** The settings as the service holds them, with the report section and a save that can be refused. */
class FakeSettings {
  readonly settings = signal<AppSettingsDto | null>(null);
  readonly saved: AppSettingsPatch[] = [];
  refuse = false;
  private answer: (() => void) | null = null;

  show(section: ReportSettingsDto): void {
    this.settings.set({ report: section } as AppSettingsDto);
  }

  save(patch: AppSettingsPatch): Promise<void> {
    this.saved.push(patch);

    return new Promise((resolve, reject) => {
      this.answer = () => {
        if (this.refuse) {
          reject(new Error('refused'));
        } else {
          const current = this.settings()!.report!;
          this.show({ ...current, ...patch.report, columns: patch.report?.columns ?? current.columns } as ReportSettingsDto);
          resolve();
        }
      };
    });
  }

  respond(): void {
    this.answer?.();
    this.answer = null;
  }
}

describe('ReportStore', () => {
  let http: HttpTestingController;
  let injector: EnvironmentInjector;
  let store: ReportStore;
  let settings: FakeSettings;
  let events: Subject<{ type: string }>;
  const chosen = signal<readonly string[]>([]);

  async function settle(): Promise<void> {
    for (let round = 0; round < 3; round++) {
      await TestBed.tick();
      await new Promise((resolve) => setTimeout(resolve, 0));
    }
  }

  /** Answers the report request that is out, and returns what it asked. */
  async function answer(): Promise<{ ids: string[]; usePmdValues: boolean }> {
    await settle();
    const request = http.expectOne((candidate) => candidate.method === 'POST' && candidate.url === '/api/report');
    const body = request.request.body as { ids: string[]; usePmdValues: boolean };

    request.flush(report(body.ids));
    await settle();

    return body;
  }

  beforeEach(() => {
    settings = new FakeSettings();
    settings.show({ columns: ['comment', 'average', 'p1'], showAverageRow: false, usePmdValues: false });
    events = new Subject();
    chosen.set([]);

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
        { provide: RecordLibraryStore, useValue: { selection: () => ({ ids: chosen }) } },
        { provide: AppSettings, useValue: settings },
        { provide: BridgeEvents, useValue: { events } },
      ],
    });

    http = TestBed.inject(HttpTestingController);
    injector = createEnvironmentInjector([ReportStore], TestBed.inject(EnvironmentInjector));
    store = injector.get(ReportStore);
  });

  afterEach(() => {
    injector.destroy();
    TestBed.resetTestingModule();
  });

  it('asks for nothing while nothing is chosen, and for every chosen record in one request', async () => {
    await settle();
    http.expectNone('/api/report');

    chosen.set(['r3', 'r1']);
    expect(await answer()).toEqual({ ids: ['r3', 'r1'], usePmdValues: false });

    expect(store.lines().map((line) => line.id)).toEqual(['r3', 'r1']);
    expect(store.columns().map((entry) => entry.key)).toEqual(['game', 'comment', 'average', 'p1']);
    expect(store.lines()[0].cells).toEqual(['Game r3', '', '100.0', '70.0']);
  });

  it('keeps the table while a further record is asked for, and drops a record taken out at once', async () => {
    chosen.set(['r1', 'r2']);
    await answer();

    chosen.set(['r1', 'r2', 'r3']);
    await settle();
    expect(store.lines().map((line) => line.id)).toEqual(['r1', 'r2']);
    await answer();
    expect(store.lines().map((line) => line.id)).toEqual(['r1', 'r2', 'r3']);

    chosen.set(['r2', 'r3']);
    await settle();
    expect(store.lines().map((line) => line.id)).toEqual(['r2', 'r3']);
    await answer();
  });

  it('orders by a column up first, then down, and back as chosen', async () => {
    chosen.set(['r1', 'r2', 'r3']);
    await answer();

    store.sortBy('p1');
    expect(store.lines().map((line) => line.id)).toEqual(['r3', 'r2', 'r1']);
    store.sortBy('p1');
    expect(store.lines().map((line) => line.id)).toEqual(['r1', 'r2', 'r3']);
    expect(store.sort()).toEqual({ key: 'p1', direction: 'descending' });
    store.sortTo('p1', null);
    expect(store.sort()).toBeNull();
  });

  it('shows a column change at once, saves it, and takes it back when the service refuses it', async () => {
    chosen.set(['r1', 'r2']);
    await answer();

    store.setColumn('cpuPower', true);
    expect(store.columnKeys()).toEqual(['comment', 'average', 'p1', 'cpuPower']);
    await settle();
    expect(settings.saved.at(-1)).toEqual({ report: { columns: ['comment', 'average', 'p1', 'cpuPower'] } });
    settings.respond();
    await settle();
    expect(store.columnKeys()).toEqual(['comment', 'average', 'p1', 'cpuPower']);

    settings.refuse = true;
    store.moveColumn('cpuPower', -1);
    expect(store.columnKeys()).toEqual(['comment', 'average', 'cpuPower', 'p1']);
    await settle();
    settings.respond();
    await settle();
    expect(store.columnKeys()).toEqual(['comment', 'average', 'p1', 'cpuPower']);
  });

  it('shows the row of averages when the setting says so and there are two rows', async () => {
    chosen.set(['r1', 'r2']);
    await answer();
    expect(store.averageCells()).toBeNull();

    store.setShowAverageRow(true);
    expect(store.averageCells()).toEqual(['Average of 2', '', '105.0', '69.5']);

    chosen.set(['r1']);
    await settle();
    expect(store.averageCells()).toBeNull();
    await answer();
  });

  it('asks again with the power switch, and when a record changed', async () => {
    chosen.set(['r1']);
    await answer();

    store.setUsePmdValues(true);
    expect((await answer()).usePmdValues).toBe(true);

    events.next({ type: 'records.changed' });
    expect(await answer()).toEqual({ ids: ['r1'], usePmdValues: true });
  });

  it('asks once more where a record changed while the answer was on its way', async () => {
    chosen.set(['r1']);
    await settle();
    const request = http.expectOne('/api/report');

    events.next({ type: 'records.changed' });
    request.flush(report(['r1']));
    await answer();

    http.expectNone('/api/report');
  });

  it('copies the table to the clipboard as text', async () => {
    let written = '';
    const clipboard = { writeText: (text: string) => ((written = text), Promise.resolve()) };
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: clipboard });

    chosen.set(['r1', 'r2']);
    await answer();
    await store.copy(true);

    expect(written.split('\n')[0]).toBe('game label\tcomment label\taverage label\tp1 label');
    expect(store.status()).toBe('Copied 2 rows with headings');
  });
});
