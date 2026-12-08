import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Observable, Subscription, filter, firstValueFrom } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { describeError } from '../../core/http/problem-details';
import { Capabilities } from '../../core/service/capabilities';
import { CaptureClient } from '../../data-access/capture-client';
import { LiveStream } from '../../data-access/live-stream';
import {
  CaptureHistoryDto,
  CaptureLiveBatch,
  CaptureLiveMetrics,
  CaptureLogEntryDto,
  CaptureProcessDto,
  CaptureProcessesDto,
  CaptureSettingsDto,
  CaptureSettingsPatch,
  CaptureStatusDto,
} from '../../data-access/capture-contracts';

/** How often the process list is asked for while the capture is shown. */
export const PROCESS_POLL_MS = 1000;

/** How often a running capture's clock moves on screen. */
const TICK_MS = 100;

/** Seconds of frames the live chart shows while no capture runs. */
export const LIVE_WINDOW_SECONDS = 20;

/** Seconds of frames kept while a capture runs; a longer capture shows its last minute. */
const LIVE_CAPTURE_SECONDS = 60;

/** Frames the moving average spans. */
const MOVING_AVERAGE_FRAMES = 20;

/** What the live chart draws: x in seconds from the chart's left edge. */
export interface LiveChartData {
  readonly x: Float64Array;
  readonly frameTimes: Float64Array;
  readonly movingAverage: Float64Array;
  /** Where "now" is on x. */
  readonly now: number;
  /** The x range shown. */
  readonly min: number;
  readonly max: number;
}

/**
 * The capture as the views see it: its state, the processes, the run history, the settings and
 * the log.
 *
 * A signal store in the root, used by whoever shows the capture - the capture view, and the compact
 * capture window that is its control column alone. It works only while somebody holds it
 * ({@link CaptureStore.acquire}): it then polls the process list once a second, which is also what
 * keeps the service's frame source running, and listens for `capture.statusChanged` and
 * `capture.historyChanged`. When the last holder lets go, it stops asking, and the service stands
 * its frame source down half a minute later.
 *
 * Times come from the service as of a moment, so the elapsed seconds of a capture and the remaining
 * seconds of a delay are counted on from that moment here, instead of asking ten times a second.
 */
@Injectable({ providedIn: 'root' })
export class CaptureStore {
  private readonly client = inject(CaptureClient);
  private readonly bridge = inject(BridgeEvents);
  private readonly capabilities = inject(Capabilities);
  private readonly stream = inject(LiveStream);

  private holders = 0;
  private liveSubscription: Subscription | null = null;
  private liveTimes: number[] = [];
  private liveFrameTimes: number[] = [];
  private liveProcessId = 0;

  /** Whether a view holds the store. */
  private readonly held = signal(false);

  /** The target's live numbers, from the stream. */
  readonly live = signal<CaptureLiveMetrics | null>(null);

  /** Counts the batches, so what is drawn from them knows when to draw again. */
  private readonly liveVersion = signal(0);

  /** When the running capture started, on the frames' clock. */
  private readonly captureStartSeconds = signal<number | null>(null);
  private poll: ReturnType<typeof setInterval> | null = null;
  private ticker: ReturnType<typeof setInterval> | null = null;
  private events: Subscription | null = null;

  /** Where the capture stands, as the service last said. */
  readonly status = signal<CaptureStatusDto | null>(null);

  /** When that answer arrived, on the page's clock. */
  private readonly statusAt = signal(0);

  /** The page's clock, moving while a capture runs or a delay counts down. */
  readonly now = signal(performance.now());

  /** The process list, as last polled. */
  readonly processes = signal<CaptureProcessesDto | null>(null);

  /** The run history. */
  readonly history = signal<CaptureHistoryDto | null>(null);

  /** The capture settings. */
  readonly settings = signal<CaptureSettingsDto | null>(null);

  /** The capture log, oldest first. */
  readonly log = signal<readonly CaptureLogEntryDto[]>([]);

  /** What the user typed into the process filter. */
  readonly filter = signal('');

  /** Whether a command is on its way. */
  readonly busy = signal(false);

  /** Why the last command was refused, until the next one. */
  readonly problem = signal<string | null>(null);

  /** Whether this service can capture at all: the capability, or the capture's own word before it is known. */
  readonly available = computed(() => {
    const capability = this.capabilities.find('capture');

    return capability ? capability.state === 'available' : (this.status()?.available ?? false);
  });

  /** Why it cannot, in the service's words. */
  readonly unavailableReason = computed(
    () => this.capabilities.reason('capture') ?? this.status()?.unavailableReason ?? null,
  );

  /** The lifecycle state; idle until the service answered. */
  readonly state = computed(() => this.status()?.state ?? 'idle');

  /** Whether a capture is under way, its delay included. */
  readonly running = computed(() => {
    const state = this.state();

    return state === 'capturing' || state === 'delay';
  });

  /** The target. */
  readonly target = computed(() => this.status()?.target ?? this.processes()?.target ?? null);

  /** The target's entry in the process list. */
  readonly targetProcess = computed<CaptureProcessDto | null>(() => {
    const target = this.target();

    return this.processes()?.processes.find((process) => process.processId === target?.processId) ?? null;
  });

  /** Seconds the running capture has recorded, counted on from the service's last word. */
  readonly elapsed = computed(() => {
    const status = this.status();

    if (status?.state !== 'capturing' || status.elapsedSeconds === null) {
      return null;
    }

    const elapsed = status.elapsedSeconds + (this.now() - this.statusAt()) / 1000;

    return status.captureTimeSeconds > 0 ? Math.min(elapsed, status.captureTimeSeconds) : elapsed;
  });

  /** Seconds left of the start delay. */
  readonly delayRemaining = computed(() => {
    const status = this.status();

    if (status?.state !== 'delay' || status.delayRemainingSeconds === null) {
      return null;
    }

    return Math.max(0, status.delayRemainingSeconds - (this.now() - this.statusAt()) / 1000);
  });

  /** How far a timed capture got, 0 to 1; null for a capture until stopped. */
  readonly progress = computed(() => {
    const status = this.status();
    const elapsed = this.elapsed();

    return status && elapsed !== null && status.captureTimeSeconds > 0
      ? Math.min(1, elapsed / status.captureTimeSeconds)
      : null;
  });

  /** The processes that match the filter, the ignored ones apart. */
  private readonly matching = computed(() => {
    const text = this.filter().trim().toLowerCase();
    const all = this.processes()?.processes ?? [];

    return text
      ? all.filter((process) => `${process.name} ${process.gameName ?? ''}`.toLowerCase().includes(text))
      : all;
  });

  /** The processes besides the target that may be captured. */
  readonly alsoPresenting = computed(() => this.matching().filter((process) => !process.isTarget && !process.ignored));

  /** The processes that present but are on the ignore list. */
  readonly ignoredPresenting = computed(() => this.matching().filter((process) => process.ignored));

  /** The target, when it matches the filter. */
  readonly listedTarget = computed(() => this.matching().find((process) => process.isTarget) ?? null);

  /** How many processes present, ignored ones included. */
  readonly presentingCount = computed(() => this.processes()?.processes.length ?? 0);

  /**
   * The live chart's data: the frames since the capture started while one runs, the last
   * {@link LIVE_WINDOW_SECONDS} otherwise, with their moving average.
   */
  readonly liveChart = computed<LiveChartData | null>(() => {
    this.liveVersion();

    const times = this.liveTimes;
    const frameTimes = this.liveFrameTimes;

    if (times.length === 0) {
      return null;
    }

    const latest = times[times.length - 1];
    const start = this.captureStartSeconds();
    const status = this.status();
    const capturing = start !== null && (status?.state === 'capturing' || status?.state === 'processing');
    const origin = capturing ? start : latest - LIVE_WINDOW_SECONDS;
    const span = capturing ? Math.max(status?.captureTimeSeconds || LIVE_WINDOW_SECONDS, latest - start) : LIVE_WINDOW_SECONDS;

    let first = 0;

    while (first < times.length && times[first] < origin) {
      first++;
    }

    const count = times.length - first;
    const x = new Float64Array(count);
    const y = new Float64Array(count);
    const average = new Float64Array(count);
    let sum = 0;

    for (let index = 0; index < count; index++) {
      const frame = frameTimes[first + index];

      x[index] = times[first + index] - origin;
      y[index] = frame;
      sum += frame;

      if (index >= MOVING_AVERAGE_FRAMES) {
        sum -= frameTimes[first + index - MOVING_AVERAGE_FRAMES];
      }

      average[index] = sum / Math.min(index + 1, MOVING_AVERAGE_FRAMES);
    }

    return { x, frameTimes: y, movingAverage: average, now: latest - origin, min: 0, max: span };
  });

  constructor() {
    // The stream runs while a view shows the capture and there is a target to watch.
    effect(() => {
      const wanted = this.held() && this.available() && this.target() !== null;

      untracked(() => (wanted ? this.watchLive() : this.unwatchLive()));
    });

    // The clock only moves while it has something to count.
    effect(() => {
      const ticking = this.running();

      untracked(() => {
        if (ticking && this.ticker === null) {
          this.ticker = setInterval(() => this.now.set(performance.now()), TICK_MS);
        } else if (!ticking && this.ticker !== null) {
          clearInterval(this.ticker);
          this.ticker = null;
        }
      });
    });
  }

  /**
   * Starts working for a view; the returned function lets go. A view takes it when its route
   * activates and gives it back when it is left, so a closed capture view costs nothing.
   */
  acquire(): () => void {
    if (++this.holders === 1) {
      this.connect();
      this.held.set(true);
    }

    let released = false;

    return () => {
      if (!released) {
        released = true;

        if (--this.holders === 0) {
          this.held.set(false);
          this.disconnect();
        }
      }
    };
  }

  /** Starts a capture of the target. */
  startCapture(): Promise<void> {
    return this.command(this.client.start(), (status) => this.setStatus(status));
  }

  /** Stops the running capture, or cancels its delay. */
  stopCapture(): Promise<void> {
    return this.command(this.client.stop(), (status) => this.setStatus(status));
  }

  /** What the capture button does. */
  toggle(): Promise<void> {
    return this.running() ? this.stopCapture() : this.startCapture();
  }

  /** Makes a process the target. */
  pin(processId: number): Promise<void> {
    return this.command(this.client.pin(processId), (processes) => this.processes.set(processes));
  }

  /** Lets the service choose the target again. */
  unpin(): Promise<void> {
    return this.command(this.client.unpin(), (processes) => this.processes.set(processes));
  }

  /** Puts a process on the ignore list. */
  ignore(name: string): Promise<void> {
    return this.command(this.client.ignore(name), (processes) => this.processes.set(processes));
  }

  /** Takes a process off the ignore list. */
  unignore(name: string): Promise<void> {
    return this.command(this.client.unignore(name), (processes) => this.processes.set(processes));
  }

  /** Empties the run history. */
  resetHistory(): Promise<void> {
    return this.command(this.client.resetHistory(), (history) => this.history.set(history));
  }

  /** Changes capture settings. */
  saveSettings(patch: CaptureSettingsPatch): Promise<void> {
    return this.command(this.client.patchSettings(patch), (settings) => this.settings.set(settings));
  }

  private connect(): void {
    this.bridge.connect();

    this.events = this.bridge.events
      .pipe(filter((event) => event.type.startsWith('capture.') || event.type === 'settings.changed'))
      .subscribe((event) => {
        if (event.type === 'capture.statusChanged') {
          this.setStatus(event.payload as CaptureStatusDto);
          this.refreshLog();
        } else if (event.type === 'capture.historyChanged') {
          this.history.set(event.payload as CaptureHistoryDto);
        } else if (event.type === 'settings.changed') {
          const capture = (event.payload as { capture?: CaptureSettingsDto }).capture;

          if (capture) {
            this.settings.set(capture);
          }
        }
      });

    this.client.state().subscribe({ next: (status) => this.setStatus(status), error: () => undefined });
    this.client.history().subscribe({ next: (history) => this.history.set(history), error: () => undefined });
    this.client.settings().subscribe({ next: (settings) => this.settings.set(settings), error: () => undefined });
    this.refreshLog();
    this.pollProcesses();
    this.poll = setInterval(() => this.pollProcesses(), PROCESS_POLL_MS);
  }

  private disconnect(): void {
    if (this.poll !== null) {
      clearInterval(this.poll);
      this.poll = null;
    }

    this.events?.unsubscribe();
    this.events = null;
  }

  private watchLive(): void {
    if (this.liveSubscription) {
      return;
    }

    this.liveSubscription = this.stream.topic<CaptureLiveBatch>('capture.live').subscribe((batch) => this.receive(batch));
  }

  private unwatchLive(): void {
    this.liveSubscription?.unsubscribe();
    this.liveSubscription = null;
    this.liveTimes = [];
    this.liveFrameTimes = [];
    this.live.set(null);
    this.liveVersion.update((version) => version + 1);
  }

  /** Takes a batch in and keeps the frames the chart can show. */
  private receive(batch: CaptureLiveBatch): void {
    if (batch.processId !== this.liveProcessId) {
      this.liveProcessId = batch.processId;
      this.liveTimes = [];
      this.liveFrameTimes = [];
    }

    for (let index = 0; index < batch.times.length; index++) {
      this.liveTimes.push(batch.times[index]);
      this.liveFrameTimes.push(batch.frameTimes[index]);
    }

    if (this.liveTimes.length > 0) {
      const latest = this.liveTimes[this.liveTimes.length - 1];
      const keepFrom = batch.captureStartSeconds !== null
        ? Math.max(batch.captureStartSeconds - 1, latest - LIVE_CAPTURE_SECONDS)
        : latest - LIVE_WINDOW_SECONDS - 1;
      let drop = 0;

      while (drop < this.liveTimes.length && this.liveTimes[drop] < keepFrom) {
        drop++;
      }

      if (drop > 0) {
        this.liveTimes.splice(0, drop);
        this.liveFrameTimes.splice(0, drop);
      }
    }

    this.captureStartSeconds.set(batch.captureStartSeconds);
    this.live.set(batch.metrics);
    this.liveVersion.update((version) => version + 1);
  }

  private pollProcesses(): void {
    this.client.processes().subscribe({ next: (processes) => this.processes.set(processes), error: () => undefined });
  }

  private refreshLog(): void {
    this.client.log().subscribe({ next: (log) => this.log.set(log), error: () => undefined });
  }

  private setStatus(status: CaptureStatusDto): void {
    this.status.set(status);
    this.statusAt.set(performance.now());
    this.now.set(performance.now());
  }

  private async command<T>(request: Observable<T>, keep: (value: T) => void): Promise<void> {
    this.busy.set(true);
    this.problem.set(null);

    try {
      keep(await firstValueFrom(request));
    } catch (failure) {
      if (failure instanceof HttpErrorResponse) {
        const described = describeError(failure);

        this.problem.set(described.detail ?? described.title);
      } else {
        throw failure;
      }
    } finally {
      this.busy.set(false);
    }
  }
}
