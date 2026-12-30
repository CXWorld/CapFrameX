import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { filter, firstValueFrom } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { hasWords } from '../../core/search';
import { ServiceStatus } from '../../core/service/service-status';
import {
  SensorDeviceDto,
  SensorDto,
  SensorHistoryDto,
  SensorSettingsPatch,
  SensorSnapshotDto,
  SensorsResponse,
} from '../../data-access/sensor-contracts';
import { SensorsClient } from '../../data-access/sensors-client';
import { CHARTED_METRICS, CsvRow, SensorStatistics, WINDOWS, sensorFor, toCsv } from './sensor-model';

/** Which sensors the list and the tables show. */
export type SensorFilter = 'all' | 'logged';

/** The readings of the charted sensors over the window, oldest first. */
export interface SensorSeries {
  /** Milliseconds since the Unix epoch. */
  readonly times: readonly number[];
  readonly values: ReadonlyMap<string, readonly (number | null)[]>;
}

const EMPTY_SERIES: SensorSeries = { times: [], values: new Map() };

/**
 * The sensor view's state: the catalogue, and the live values while the view is open.
 *
 * Provided by the view, not by the root: it lives exactly as long as the view does. Its lease on
 * the service's sensors is taken when the view opens and released when it closes, so the service
 * reads nothing while nobody looks (architecture plan 8.1). The lease is renewed every
 * {@link SensorStore.RenewEveryMs}; a window that closes without releasing it lets it run out.
 *
 * The values arrive as `sensors.snapshot` on the event stream, once a second however often the
 * sensors are read; each is the mean of the last two seconds, which the service computes as it does
 * the statistics over the chosen window. The charts keep what the snapshots brought, after the
 * history the service had when the view opened or the window changed - the same means.
 */
@Injectable()
export class SensorStore {
  /** How often the lease is renewed; a third of its lifetime, so one lost request does not end it. */
  static readonly RenewEveryMs = 10_000;

  private readonly client = inject(SensorsClient);
  private readonly bridge = inject(BridgeEvents);
  private readonly status = inject(ServiceStatus);

  private leaseId: string | null = null;
  private renewal: ReturnType<typeof setInterval> | null = null;
  private starting = false;
  private stopped = false;

  /** Whether the view shows live values; a tab that does not lets the lease go. */
  private wanted = true;

  /** The hardware, its sensors and what is logged; nothing until the service answered. */
  readonly catalog = signal<SensorsResponse | null>(null);

  /** Whether the catalogue is still on its way. */
  readonly loading = signal(true);

  /** Whether the sensors are being read for this view. */
  readonly live = signal(false);

  /** Why there are no live values, in the service's words, when it gave one. */
  readonly liveError = signal<string | null>(null);

  /** The window the statistics and the charts cover, in seconds. */
  readonly windowSeconds = signal<number>(WINDOWS[1].seconds);

  /** The hardware whose table is shown, by id; the first one until the user picks another. */
  readonly selectedDeviceId = signal<string | null>(null);

  /** All sensors, or only the logged ones. */
  readonly filter = signal<SensorFilter>('all');

  /** What the user typed into the filter field. */
  readonly search = signal('');

  /** Whether a change of the selection or the polling interval is on its way. */
  readonly saving = signal(false);

  private readonly values = signal<ReadonlyMap<string, number | null>>(new Map());
  private readonly statistics = signal<ReadonlyMap<string, SensorStatistics>>(new Map());

  /** The readings of the charted sensors over the window. */
  readonly series = signal<SensorSeries>(EMPTY_SERIES);

  /** When the latest snapshot was read. */
  readonly updatedAt = signal<number | null>(null);

  /** How many sensors there are, and how many captures log. */
  readonly counts = computed(() => {
    const sensors = (this.catalog()?.devices ?? []).flatMap((device) => device.sensors);

    return { total: sensors.length, logged: sensors.filter((sensor) => sensor.logged).length };
  });

  /** The hardware the list shows: every device that has a sensor the filter lets through. */
  readonly devices = computed<readonly SensorDeviceDto[]>(() =>
    (this.catalog()?.devices ?? []).filter((device) => this.visibleSensors(device).length > 0),
  );

  /** The sensors the tiles and the charts draw: the ones that serve their well-known metrics. */
  private readonly chartedIds = computed<ReadonlySet<string>>(() => {
    const catalog = this.catalog();

    return new Set(
      CHARTED_METRICS.map((metric) => sensorFor(catalog, metric)?.id).filter((id): id is string => !!id),
    );
  });

  /** The device whose table is shown. */
  readonly selectedDevice = computed<SensorDeviceDto | null>(() => {
    const devices = this.devices();
    const id = this.selectedDeviceId();

    return devices.find((device) => device.id === id) ?? devices.find((device) => device.kind === 'gpu') ?? devices[0] ?? null;
  });

  constructor() {
    this.bridge.connect();

    this.bridge.events
      .pipe(
        filter((event) => event.type === 'sensors.snapshot'),
        takeUntilDestroyed(),
      )
      .subscribe((event) => this.apply(event.payload as SensorSnapshotDto));

    this.bridge.events
      .pipe(
        filter((event) => event.type === 'sensors.deviceChanged'),
        takeUntilDestroyed(),
      )
      .subscribe((event) => this.catalog.set(event.payload as SensorsResponse));

    // The view may open before the service is up, and the service may restart under it: whenever
    // it is online and this view holds no lease, it starts again.
    effect(() => {
      if (this.status.online()) {
        untracked(() => {
          if (!this.live() && !this.starting && (this.wanted || !this.catalog())) {
            void this.start();
          }
        });
      }
    });

    inject(DestroyRef).onDestroy(() => this.stop());
  }

  /** The sensors of a device that the filter lets through: by their name, their device and what they measure. */
  visibleSensors(device: SensorDeviceDto): readonly SensorDto[] {
    const search = this.search();
    const loggedOnly = this.filter() === 'logged';

    return device.sensors.filter(
      (sensor) =>
        (!loggedOnly || sensor.logged) &&
        hasWords(`${sensor.name} ${device.name} ${sensor.type} ${sensor.unit}`, search),
    );
  }

  /** The latest value of a sensor. */
  valueOf(id: string): number | null {
    return this.values().get(id) ?? null;
  }

  /** The statistics of a sensor over the window. */
  statisticsOf(id: string): SensorStatistics | null {
    return this.statistics().get(id) ?? null;
  }

  /** The sensor that serves a well-known metric, if this machine has one. */
  sensorFor(metric: string): SensorDto | null {
    return sensorFor(this.catalog(), metric);
  }

  /** Opens a device's table. */
  select(deviceId: string): void {
    this.selectedDeviceId.set(deviceId);
  }

  /** Changes the window, which the service then computes the statistics over. */
  async setWindow(seconds: number): Promise<void> {
    if (seconds === this.windowSeconds()) {
      return;
    }

    // The statistics stay until the next snapshot brings those of the new window: a table that is
    // empty for a moment flickers and says nothing.
    this.windowSeconds.set(seconds);

    if (this.leaseId) {
      try {
        await firstValueFrom(this.client.renew(this.leaseId, { windowSeconds: seconds }));
      } catch {
        await this.reacquire();
      }
    }

    await this.loadHistory();
  }

  /**
   * Whether the view shows live values. Off, the lease goes - the service reads nothing for a tab
   * that shows none - and on again, a new one is taken.
   */
  async setLive(on: boolean): Promise<void> {
    this.wanted = on;

    if (!on) {
      this.releaseLease();

      return;
    }

    if (!this.live() && !this.starting && this.catalog()?.telemetry.state === 'available') {
      await this.acquire();
    }
  }

  /** Logs a sensor with captures, or stops logging it. */
  setLogged(sensor: SensorDto, logged: boolean): Promise<void> {
    return this.change({ logged: { [sensor.id]: logged } });
  }

  /**
   * Logs a device with captures or stops it. On means its default sensors, or all of them where it
   * has no default - a drive's temperatures, say; off means none.
   */
  setDeviceLogged(device: SensorDeviceDto, logged: boolean): Promise<void> {
    const defaults = device.sensors.some((sensor) => sensor.loggedByDefault);
    const changes: Record<string, boolean> = {};

    for (const sensor of device.sensors) {
      changes[sensor.id] = logged && (sensor.loggedByDefault || !defaults);
    }

    return this.change({ logged: changes });
  }

  /** Puts every sensor back on its default. */
  resetLogged(): Promise<void> {
    return this.change({ resetLogged: true });
  }

  /** How often the sensors are read. */
  setPollingInterval(milliseconds: number): Promise<void> {
    return this.change({ pollingIntervalMs: milliseconds });
  }

  /** Asks the service for its hardware again. */
  async refresh(): Promise<void> {
    this.catalog.set(await firstValueFrom(this.client.refresh()));
  }

  /** The sensors the filter shows, with what they read, as CSV. */
  csv(): string {
    const rows: CsvRow[] = this.devices().flatMap((device) =>
      this.visibleSensors(device).map((sensor) => ({
        device: device.name,
        sensor,
        now: this.valueOf(sensor.id),
        statistics: this.statisticsOf(sensor.id),
      })),
    );

    return toCsv(rows, this.windowSeconds());
  }

  private async change(patch: SensorSettingsPatch): Promise<void> {
    this.saving.set(true);

    try {
      this.catalog.set(await firstValueFrom(this.client.change(patch)));
    } finally {
      this.saving.set(false);
    }
  }

  private async start(): Promise<void> {
    this.starting = true;

    try {
      const catalog = await firstValueFrom(this.client.catalog());

      if (this.stopped) {
        return;
      }

      this.catalog.set(catalog);
      this.loading.set(false);

      if (catalog.telemetry.state !== 'available') {
        this.liveError.set(catalog.telemetry.reason ?? 'Sensors cannot be read on this machine.');

        return;
      }

      if (this.wanted) {
        await this.acquire();
      }
    } catch {
      // The service is not there yet. The status light turning on starts this again.
      this.loading.set(false);
    } finally {
      this.starting = false;
    }
  }

  private async acquire(): Promise<void> {
    try {
      const lease = await firstValueFrom(this.client.acquire({ windowSeconds: this.windowSeconds() }));

      // The view closed, or left the live tab, while the lease was on its way.
      if (this.stopped || !this.wanted) {
        this.client.release(lease.id).subscribe({ error: () => undefined });

        return;
      }

      this.leaseId = lease.id;
      this.live.set(true);
      this.liveError.set(null);
      this.renewal ??= setInterval(() => void this.renew(), SensorStore.RenewEveryMs);
      await this.loadHistory();
    } catch (failure) {
      this.live.set(false);
      this.liveError.set(reasonOf(failure));
    }
  }

  private async renew(): Promise<void> {
    if (!this.leaseId) {
      return;
    }

    try {
      await firstValueFrom(this.client.renew(this.leaseId));
    } catch (failure) {
      if (failure instanceof HttpErrorResponse && failure.status === 404) {
        // It ran out - the machine slept, say. A new one starts the reading again.
        await this.reacquire();
      } else {
        this.dropLease();
      }
    }
  }

  private async reacquire(): Promise<void> {
    this.leaseId = null;
    await this.acquire();
  }

  /** The service went away: the next time it is online, the view starts over. */
  private dropLease(): void {
    this.leaseId = null;
    this.live.set(false);

    if (this.renewal !== null) {
      clearInterval(this.renewal);
      this.renewal = null;
    }
  }

  private async loadHistory(): Promise<void> {
    const ids = [...this.chartedIds()];

    if (ids.length === 0) {
      this.series.set(EMPTY_SERIES);

      return;
    }

    try {
      const history = await firstValueFrom(this.client.history(this.windowSeconds(), ids));

      this.series.set(fromHistory(history));
    } catch {
      this.series.set(EMPTY_SERIES);
    }
  }

  private stop(): void {
    this.stopped = true;
    this.releaseLease();
  }

  private releaseLease(): void {
    if (this.renewal !== null) {
      clearInterval(this.renewal);
      this.renewal = null;
    }

    if (this.leaseId) {
      // Not tied to this view's lifetime: the request has to go out after the view is gone.
      this.client.release(this.leaseId).subscribe({ error: () => undefined });
      this.leaseId = null;
    }

    this.live.set(false);
  }

  private apply(snapshot: SensorSnapshotDto): void {
    // Every window on the stream hears every snapshot; one taken for another view's lease is not
    // this view's business while it holds none.
    if (!this.live()) {
      return;
    }

    const values = new Map<string, number | null>();

    for (const value of snapshot.values) {
      values.set(value.id, value.value);
    }

    this.values.set(values);
    this.updatedAt.set(Date.parse(snapshot.timestamp));

    const block = snapshot.windows.find((window) => window.seconds === this.windowSeconds());

    if (block) {
      const statistics = new Map<string, SensorStatistics>();

      for (const item of block.statistics) {
        statistics.set(item.id, { minimum: item.minimum, average: item.average, maximum: item.maximum });
      }

      this.statistics.set(statistics);
    }

    // Only what is drawn is kept: a series per sensor of the catalogue would copy hundreds of
    // arrays every second for nothing.
    const charted = this.chartedIds();
    const drawn = new Map([...values].filter(([id]) => charted.has(id)));

    this.series.set(appendTo(this.series(), Date.parse(snapshot.timestamp), drawn, this.windowSeconds()));
  }
}

/** The service's history in the shape the charts read. */
export function fromHistory(history: SensorHistoryDto): SensorSeries {
  return {
    times: history.times,
    values: new Map(history.series.map((series) => [series.id, series.values])),
  };
}

/**
 * Adds one snapshot to the charted series and drops what fell out of the window. A snapshot that
 * is not newer than the last point - the history answered after it arrived - adds nothing.
 */
export function appendTo(
  series: SensorSeries,
  time: number,
  values: ReadonlyMap<string, number | null>,
  windowSeconds: number,
): SensorSeries {
  const last = series.times.at(-1);

  if (last !== undefined && time <= last) {
    return series;
  }

  const oldest = time - windowSeconds * 1000;
  let first = 0;

  while (first < series.times.length && series.times[first] < oldest) {
    first++;
  }

  const times = [...series.times.slice(first), time];
  const next = new Map<string, readonly (number | null)[]>();
  const ids = new Set([...series.values.keys(), ...values.keys()]);

  for (const id of ids) {
    const before = series.values.get(id) ?? new Array<number | null>(series.times.length).fill(null);

    next.set(id, [...before.slice(first), values.get(id) ?? null]);
  }

  return { times, values: next };
}

function reasonOf(failure: unknown): string {
  if (failure instanceof HttpErrorResponse) {
    const detail = (failure.error as { detail?: string } | null)?.detail;

    return detail ?? 'The service did not start reading the sensors.';
  }

  return 'The service did not start reading the sensors.';
}
