import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { CaptureLiveMetrics } from '../../data-access/capture-contracts';
import { CaptureStore } from './capture-store';

/** How a state reads in the banner. */
const STATE_LABELS: Readonly<Record<string, string>> = {
  idle: 'Idle',
  armed: 'Ready',
  delay: 'Starting',
  capturing: 'Recording',
  processing: 'Processing',
};

/**
 * The banner over the capture: where it stands, how far it got, and the target's live numbers.
 *
 * The seconds count on the page's clock between the service's answers; the numbers come from the
 * live stream.
 */
@Component({
  selector: 'cx-capture-state',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-capture-state', '[attr.data-state]': 'store.state()' },
  template: `
    <div class="row">
      <div class="clock">
        <p class="state">
          <i class="dot" aria-hidden="true"></i>
          <span class="label">{{ label() }}</span>
          @if (runLabel(); as run) {
            <span class="run">· {{ run }}</span>
          }
        </p>
        <p class="big" aria-live="polite">
          {{ clock() }}
          @if (clockUnit(); as unit) {
            <small>{{ unit }}</small>
          }
        </p>
      </div>

      <div class="numbers">
        <div><p class="caption">Current</p><p class="value">{{ number(live()?.current, 0) }}<small>fps</small></p></div>
        <div><p class="caption">Average</p><p class="value">{{ number(live()?.average, 1) }}<small>fps</small></p></div>
        <div><p class="caption">1% low</p><p class="value">{{ number(live()?.onePercentLow, 1) }}<small>fps</small></p></div>
        <div><p class="caption">Frame time</p><p class="value">{{ number(live()?.frameTime, 1) }}<small>ms</small></p></div>
      </div>
    </div>

    <div class="progress" role="progressbar" aria-label="Capture progress" [attr.aria-valuenow]="percent()" aria-valuemin="0" aria-valuemax="100">
      <i [style.width.%]="percent()"></i>
    </div>

    @if (store.problem(); as problem) {
      <p class="problem" role="alert">{{ problem }}</p>
    } @else if (note(); as note) {
      <p class="note">{{ note }}</p>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-5);
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);

      --dot: var(--cx-text-faint);
      --bar: var(--cx-text-accent);
    }

    :host([data-state='armed']) {
      --dot: var(--cx-good);
    }

    :host([data-state='delay']) {
      --dot: var(--cx-warn);
      --bar: var(--cx-warn);
    }

    :host([data-state='capturing']) {
      --dot: var(--cx-alert);
      --bar: var(--cx-alert);
    }

    .row {
      display: flex;
      gap: 28px;
    }

    .clock {
      flex: none;
      min-width: 176px;
    }

    .state {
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

    :host([data-state='capturing']) .dot {
      box-shadow: 0 0 0 3px color-mix(in srgb, var(--cx-alert) 25%, transparent);
    }

    :host([data-state='capturing']) .label {
      color: var(--cx-alert-text);
    }

    .big {
      margin-top: 4px;
      font-family: var(--cx-font-display);
      font-size: 34px;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.1;
      white-space: nowrap;
    }

    small {
      margin-left: 4px;
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: 14px;
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .numbers {
      display: grid;
      flex: 1;
      grid-template-columns: repeat(4, minmax(0, 1fr));
    }

    .numbers > div {
      padding-left: 18px;
      border-left: 1px solid var(--cx-line);
    }

    .caption {
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .value {
      margin-top: 4px;
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.2;
      white-space: nowrap;
    }

    .value small {
      font-size: var(--cx-text-12);
    }

    .progress {
      height: 6px;
      overflow: hidden;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
    }

    .progress i {
      display: block;
      height: 100%;
      border-radius: inherit;
      background: var(--bar);
      transition: width 0.1s linear;
    }

    .note,
    .problem {
      margin-top: calc(-1 * var(--cx-space-2));
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .problem {
      color: var(--cx-alert-text);
    }
  `,
})
export class CaptureState {
  protected readonly store = inject(CaptureStore);

  /** The target's live numbers, or nothing while none arrive. */
  readonly live = input<CaptureLiveMetrics | null>(null);

  protected readonly label = computed(() => STATE_LABELS[this.store.state()] ?? this.store.state());

  protected readonly runLabel = computed(() => {
    const status = this.store.status();

    return status?.run ? `run ${status.run} of ${status.runs}` : null;
  });

  /** The big number: the seconds of a capture, the countdown of a delay. */
  protected readonly clock = computed(() => {
    const state = this.store.state();
    const status = this.store.status();

    if (state === 'delay') {
      return (this.store.delayRemaining() ?? 0).toFixed(1);
    }

    if (state === 'capturing') {
      return (this.store.elapsed() ?? 0).toFixed(1);
    }

    if (state === 'processing') {
      return status && status.captureTimeSeconds > 0 ? status.captureTimeSeconds.toFixed(1) : '…';
    }

    return state === 'armed' ? '0.0' : '–';
  });

  protected readonly clockUnit = computed(() => {
    const state = this.store.state();
    const time = this.store.status()?.captureTimeSeconds ?? 0;

    if (state === 'delay') {
      return 's delay';
    }

    if (state === 'idle') {
      return null;
    }

    return time > 0 ? `/ ${time.toFixed(1)} s` : 's';
  });

  protected readonly percent = computed(() => {
    const state = this.store.state();

    if (state === 'processing') {
      return 100;
    }

    const progress = this.store.progress();

    return progress === null ? 0 : Math.round(progress * 1000) / 10;
  });

  /** A line under the bar: why nothing can be captured, or what happened last. */
  protected readonly note = computed(() => {
    if (!this.store.available()) {
      return this.store.unavailableReason() ?? 'This service cannot capture.';
    }

    const status = this.store.status();

    if (this.store.state() === 'idle' && !status?.target) {
      return 'Waiting for a game to present. The process list shows what does.';
    }

    if (this.store.state() === 'capturing' && (status?.captureTimeSeconds ?? 0) === 0) {
      return 'Records until it is stopped.';
    }

    return status?.message ?? null;
  });

  protected number(value: number | null | undefined, digits: number): string {
    return value === null || value === undefined || !Number.isFinite(value) ? '–' : value.toFixed(digits);
  }
}
