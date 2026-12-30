import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, exhaustMap, filter, firstValueFrom, switchMap, timer } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { describeError } from '../../core/http/problem-details';
import { silently } from '../../core/http/silent';
import { ServiceStatus } from '../../core/service/service-status';
import { AppSettings } from '../../core/settings/app-settings';
import { PowerMeterDto, PowerReadingsDto, PowerSettingsDto, PowerStatusDto } from '../../data-access/power';
import { fittingSample } from './power-model';

/**
 * The power measurement device: which one, whether it measures, and what.
 *
 * The device measures from its start to its stop, whoever looks: this asks for the readings while the view is open and it measures, and the
 * service goes on when the view is closed. That is why the store belongs to the view and nothing is stopped with it.
 */
@Injectable()
export class PowerStore {
  /** How often the readings are asked for. */
  static readonly PollMs = 500;

  private readonly http = inject(HttpClient);
  private readonly settings = inject(AppSettings);

  private readonly said = signal<PowerStatusDto | null>(null);
  private readonly read = signal<PowerReadingsDto | null>(null);
  private readonly refused = signal<string | null>(null);
  private readonly pending = signal(false);
  private readonly chosenMeter = signal<string | null>(null);
  private readonly chosenPort = signal<string | null>(null);

  /** How it stands; nothing until the service answered. */
  readonly status = this.said.asReadonly();

  /** What was measured over the window, the last answer. */
  readonly readings = this.read.asReadonly();

  /** How many seconds the chart and the statistics cover. */
  readonly windowSeconds = signal(30);

  readonly measuring = computed(() => this.said()?.state === 'measuring');

  /** Whether it is being started, by whomever, or a request of ours is on its way. */
  readonly busy = computed(() => this.pending() || this.said()?.state === 'starting');

  /** What the user has set; a service that does not know it sends none. */
  readonly options = computed(() => this.settings.settings()?.power ?? null);

  /** The device the controls are about: the one that measures, else the one chosen, else the one of the last time. */
  readonly meter = computed<PowerMeterDto | null>(() => {
    const status = this.said();
    const meters = status?.meters ?? [];
    const wanted = this.measuring() || status?.state === 'starting' ? status?.meter : (this.chosenMeter() ?? this.options()?.meter);

    return meters.find((meter) => meter.id === wanted) ?? meters.find((meter) => meter.available) ?? meters[0] ?? null;
  });

  /** The serial port; the only one there is needs no choice. */
  readonly port = computed<string | null>(() => {
    const status = this.said();
    const ports = this.meter()?.ports ?? [];

    if (this.measuring() || status?.state === 'starting') {
      return status?.port ?? null;
    }

    return [this.chosenPort(), this.options()?.port].find((port) => port && ports.includes(port)) ?? (ports.length === 1 ? ports[0] : null);
  });

  /** The time a reading stands for. */
  readonly sampleMs = computed(() => {
    const meter = this.meter();

    return meter ? fittingSample(meter, this.options()?.sampleMs) : null;
  });

  /** Why it cannot be started as things are chosen. */
  readonly obstacle = computed(() => {
    const meter = this.meter();

    if (!meter) {
      return this.said() ? 'This service knows no power measurement device.' : 'Asking the service…';
    }

    if (!meter.available) {
      return meter.reason ?? 'Not available';
    }

    if (meter.needsPort && this.port() === null) {
      return meter.ports.length === 0 ? 'No serial port found. Connect the device and look again.' : 'Choose the serial port the device is at.';
    }

    return null;
  });

  /** What went wrong, in the service's words. */
  readonly problem = computed(() => this.refused() ?? (this.said()?.state === 'failed' ? (this.said()?.problem ?? 'The measurement ended.') : null));

  constructor() {
    const online = inject(ServiceStatus).online;

    // Asked when the tab opens, and again when a service that was gone is back: it measures nothing then.
    void this.look();

    let gone = false;

    effect(() => {
      if (online()) {
        untracked(() => gone && void this.look());
        gone = false;
      } else {
        gone = true;
      }
    });

    const bridge = inject(BridgeEvents);

    bridge.connect();
    bridge.events
      .pipe(
        filter((event) => event.type === 'power.changed'),
        takeUntilDestroyed(),
      )
      .subscribe((event) => this.said.set(event.payload as PowerStatusDto));

    const asked = computed(() => (this.measuring() ? this.windowSeconds() : null));

    toObservable(asked)
      .pipe(
        switchMap((seconds) =>
          seconds === null
            ? EMPTY
            : timer(0, PowerStore.PollMs).pipe(
                filter(() => document.visibilityState !== 'hidden'),
                exhaustMap(() =>
                  this.http
                    .get<PowerReadingsDto>('/api/power/readings', { params: { seconds }, context: silently() })
                    .pipe(catchError(() => EMPTY)),
                ),
              ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((readings) => this.read.set(readings));
  }

  chooseMeter(id: string): void {
    this.refused.set(null);
    this.chosenMeter.set(id);
  }

  choosePort(port: string): void {
    this.refused.set(null);
    this.chosenPort.set(port);
  }

  /** Changes what is kept in the settings. The settings say what went wrong, as everywhere. */
  async set(patch: Partial<PowerSettingsDto>): Promise<void> {
    try {
      await this.settings.save({ power: patch });
    } catch {
      // Shown already.
    }
  }

  /** Asks how it stands and which ports there are; a device plugged in a moment ago is announced by nobody. */
  async look(): Promise<void> {
    try {
      this.said.set(await firstValueFrom(this.http.get<PowerStatusDto>('/api/power', { context: silently() })));
    } catch {
      // The status bar says that the service is gone.
    }
  }

  start(): Promise<void> {
    this.read.set(null);

    return this.send('/api/power/start', { meter: this.meter()?.id, port: this.port() });
  }

  stop(): Promise<void> {
    return this.send('/api/power/stop', null);
  }

  /** Silent: why a device does not measure belongs beside the button, not among the errors of the window. */
  private async send(url: string, body: unknown): Promise<void> {
    this.pending.set(true);
    this.refused.set(null);

    try {
      this.said.set(await firstValueFrom(this.http.post<PowerStatusDto>(url, body, { context: silently() })));
    } catch (failure) {
      const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;

      this.refused.set(described?.detail ?? described?.title ?? 'The service did not answer.');
      void this.look();
    } finally {
      this.pending.set(false);
    }
  }
}
