import { CdkMenu, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject } from '@angular/core';
import { Router } from '@angular/router';

import { AppMode } from '../../core/shell/app-mode';
import { Icon } from '../../ui/icon/icon';
import { Ring, RingSegment } from '../../ui/ring/ring';
import { LiveChart } from '../../visualization/live-chart';
import { CaptureHistory } from './capture-history';
import { CaptureSettings } from './capture-settings';
import { CaptureStore } from './capture-store';

/**
 * The capture's control column: the target, the state with its clock and the live numbers, start
 * and stop, the three settings that matter while benchmarking, and the last runs.
 *
 * It stands alone - it holds the capture store itself and needs nothing around it - because it is
 * the whole window of the compact Capture mode (UI plan 4a, `capture-compact.html`, 420 × 640). The
 * capture view shows the same parts spread over its workspace; both are the same store, cards and
 * service, so the two cannot disagree. The mode switch that opens this window is the shell's.
 */
@Component({
  selector: 'cx-capture-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CaptureHistory, CaptureSettings, CdkMenu, CdkMenuItemRadio, CdkMenuTrigger, Icon, LiveChart, Ring],
  host: { class: 'cx-capture-panel', '[attr.data-state]': 'store.state()' },
  template: `
    <button type="button" class="target" [cdkMenuTriggerFor]="targets" [disabled]="!store.available()">
      <cx-icon name="device-gamepad-2" [size]="16" />
      <span class="cx-visually-hidden">Capture target:</span>
      <b>{{ store.target()?.processName ?? (store.available() ? 'No target' : 'Capture unavailable') }}</b>
      @if (store.target(); as target) {
        <span class="badge">{{ target.pinned ? 'pinned' : 'auto' }}</span>
      }
      <span class="end">
        {{ store.targetProcess()?.graphicsApi ?? '' }}
        <cx-icon name="chevron-down" [size]="14" />
      </span>
    </button>

    <ng-template #targets>
      <div class="cx-menu" cdkMenu aria-label="Capture target">
        <button
          type="button"
          class="cx-menu-item"
          cdkMenuItemRadio
          [cdkMenuItemChecked]="!store.target()?.pinned"
          (cdkMenuItemTriggered)="store.unpin()"
        >
          Choose automatically
        </button>
        <hr class="cx-menu-separator" />
        @for (process of candidates(); track process.processId) {
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="!!store.target()?.pinned && store.target()?.processId === process.processId"
            (cdkMenuItemTriggered)="store.pin(process.processId)"
          >
            {{ process.name }} · {{ process.framesPerSecond.toFixed(0) }} fps
          </button>
        } @empty {
          <p class="cx-menu-label">No process is presenting.</p>
        }
      </div>
    </ng-template>

    <section class="card state">
      <div class="row">
        <div class="ringbox">
          <cx-ring [segments]="ring()" [size]="112" [width]="8" />
          <div class="mid">
            <p class="big">{{ clock() }}</p>
            <p class="caption">{{ clockCaption() }}</p>
          </div>
        </div>
        <div class="grow">
          <p class="state-line">
            <i class="dot" aria-hidden="true"></i>
            <span class="label">{{ stateLabel() }}</span>
            @if (store.status()?.run; as run) {
              <span>· run {{ run }} of {{ store.status()?.runs }}</span>
            }
          </p>
          <p class="current">{{ number(store.live()?.current, 0) }}<small>fps</small></p>
          <p class="caption">{{ liveCaption() }}</p>
        </div>
      </div>
      <cx-live-chart class="strip" [bare]="true" [data]="store.liveChart()" />
      @if (store.problem() ?? (store.available() ? null : store.unavailableReason()); as problem) {
        <p class="problem" role="alert">{{ problem }}</p>
      }
    </section>

    <button
      type="button"
      class="cx-button go"
      [class.primary]="!store.running()"
      [class.danger]="store.running()"
      [disabled]="!canPress()"
      (click)="store.toggle()"
    >
      <cx-icon [name]="store.running() ? 'player-stop' : 'player-record'" [size]="16" />
      {{ store.running() ? (store.state() === 'delay' ? 'Cancel' : 'Stop capture') : 'Start capture' }}
      @if (store.settings()?.hotkey; as key) {
        <kbd>{{ key }}</kbd>
      }
    </button>

    <cx-capture-settings variant="compact" />

    <cx-capture-history class="runs" variant="list" [live]="store.live()">
      <p class="footer">
        <span class="caption">average · {{ secondName() }}, in fps</span>
        <a href="/analysis" (click)="openInAnalysis($event)">Open in Analysis<cx-icon name="arrow-up-right" [size]="13" /></a>
      </p>
    </cx-capture-history>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-height: 0;
      padding: var(--cx-space-6);

      --dot: var(--cx-text-faint);
      --ring: var(--cx-text-accent);
    }

    :host([data-state='armed']) {
      --dot: var(--cx-good);
    }

    :host([data-state='delay']) {
      --dot: var(--cx-warn);
      --ring: var(--cx-warn);
    }

    :host([data-state='capturing']) {
      --dot: var(--cx-alert);
      --ring: var(--cx-alert);
    }

    .target {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
      height: 36px;
      padding: 0 var(--cx-space-4);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      text-align: left;
      cursor: pointer;
    }

    .target b {
      overflow: hidden;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .badge {
      padding: 1px 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-bg-accent);
      color: var(--cx-text-accent);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
    }

    .end {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-2);
      margin-left: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .card {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .state {
      flex: none;
    }

    .row {
      display: flex;
      align-items: center;
      gap: var(--cx-space-6);
    }

    .ringbox {
      position: relative;
      flex: none;
      width: 112px;
      height: 112px;
    }

    .mid {
      position: absolute;
      inset: 0;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
    }

    .big {
      font-family: var(--cx-font-display);
      font-size: 26px;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      line-height: 1.1;
    }

    .grow {
      flex: 1;
      min-width: 0;
    }

    .state-line {
      display: flex;
      align-items: center;
      gap: 6px;
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .dot {
      width: 8px;
      height: 8px;
      border-radius: 50%;
      background: var(--dot);
    }

    :host([data-state='capturing']) .label {
      color: var(--cx-alert-text);
    }

    .current {
      margin-top: 6px;
      font-family: var(--cx-font-display);
      font-size: 38px;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.1;
    }

    small {
      margin-left: 4px;
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: 14px;
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .caption {
      margin-top: 2px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .strip {
      height: 62px;
    }

    .problem {
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
    }

    .go {
      flex: none;
      height: 38px;
      font-size: var(--cx-text-13);
    }

    .go kbd {
      border-color: rgb(255 255 255 / 0.3);
      background: rgb(255 255 255 / 0.16);
      color: inherit;
    }

    .runs {
      flex: 1;
    }

    .footer {
      display: flex;
      flex: none;
      align-items: center;
      justify-content: space-between;
      margin-top: auto;
    }

    .footer a {
      display: inline-flex;
      align-items: center;
      gap: 3px;
      color: var(--cx-text-accent);
      font-size: var(--cx-text-12);
      text-decoration: none;
    }
  `,
})
export class CapturePanel {
  protected readonly store = inject(CaptureStore);

  private readonly mode = inject(AppMode);
  private readonly router = inject(Router);

  constructor() {
    inject(DestroyRef).onDestroy(this.store.acquire());
  }

  /** Processes that may be chosen as the target. */
  protected readonly candidates = computed(() => (this.store.processes()?.processes ?? []).filter((process) => !process.ignored));

  protected readonly ring = computed<readonly RingSegment[]>(() => {
    const state = this.store.state();
    const progress = state === 'processing' ? 1 : (this.store.progress() ?? 0);

    return [{ percent: progress * 100, color: 'var(--ring)' }];
  });

  protected readonly clock = computed(() => {
    switch (this.store.state()) {
      case 'capturing':
        return (this.store.elapsed() ?? 0).toFixed(1);
      case 'delay':
        return (this.store.delayRemaining() ?? 0).toFixed(1);
      case 'processing':
        return '…';
      default:
        return (this.store.settings()?.captureTimeSeconds ?? 0).toFixed(0);
    }
  });

  protected readonly clockCaption = computed(() => {
    const time = this.store.status()?.captureTimeSeconds ?? this.store.settings()?.captureTimeSeconds ?? 0;

    switch (this.store.state()) {
      case 'capturing':
        return time > 0 ? `of ${time.toFixed(0)} s` : 'seconds';
      case 'delay':
        return 's delay';
      case 'processing':
        return 'processing';
      default:
        return time > 0 ? 's capture' : 'until stopped';
    }
  });

  protected readonly stateLabel = computed(() => {
    switch (this.store.state()) {
      case 'armed':
        return 'Ready';
      case 'delay':
        return 'Starting';
      case 'capturing':
        return 'Recording';
      case 'processing':
        return 'Processing';
      default:
        return 'Idle';
    }
  });

  protected readonly liveCaption = computed(() => {
    const live = this.store.live();

    if (!live) {
      return 'No frames yet';
    }

    return `${this.number(live.frameTime, 1)} ms · average ${this.number(live.average, 1)} · 1% low ${this.number(live.onePercentLow, 1)}`;
  });

  protected readonly secondName = computed(() => {
    const key = this.store.history()?.secondMetric ?? 'p1';

    return key === 'p1' ? 'P1' : key;
  });

  protected readonly canPress = computed(() => {
    const state = this.store.state();

    return !this.store.busy() && this.store.available() && (state === 'armed' || state === 'capturing' || state === 'delay');
  });

  /**
   * "Open in Analysis": the runs are records, and records are read in the full window. The mode
   * switch keeps the view it is on, so the analysis is asked for after it.
   */
  protected async openInAnalysis(event: Event): Promise<void> {
    event.preventDefault();
    await this.mode.choose('full');
    await this.router.navigateByUrl('/analysis');
  }

  protected number(value: number | null | undefined, digits: number): string {
    return value === null || value === undefined || !Number.isFinite(value) ? '–' : value.toFixed(digits);
  }
}
