import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';

import { Card } from '../../ui/card/card';
import { Icon } from '../../ui/icon/icon';
import { Ring, RingSegment } from '../../ui/ring/ring';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { BarItem, BarList } from '../../visualization/bar-list';
import { formatValue } from './analysis-format';
import { AnalysisStore } from './analysis-store';
import { MetricStore } from './metric-store';

/** The units the percentile bars can be read in. */
type BarUnit = 'fps' | 'ms';

const UNITS: readonly SegmentedOption[] = [
  { id: 'fps', label: 'FPS' },
  { id: 'ms', label: 'ms' },
];

/**
 * The three cards under the tiles: how evenly the frames came, the percentile bars, and the
 * latency.
 *
 * Every number is the service's. The bars read in frame rate or, as 1.x's statistics could, in
 * frame times - not the reciprocals of the rates but the frame time statistics 1.x lists, under
 * the names it gives them.
 */
@Component({
  selector: 'cx-analysis-cards',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BarList, Card, Icon, Ring, RouterLink, Segmented],
  host: { class: 'cx-analysis-cards', '[class.refreshing]': 'store.refreshing()' },
  template: `
    <cx-card heading="Frame pacing">
      <a
        class="cx-icon-button corner"
        routerLink="/settings"
        title="The stuttering factor and the low-FPS threshold are analysis settings"
        aria-label="Stutter and low-FPS thresholds in the settings"
      >
        <cx-icon name="settings" [size]="14" />
      </a>

      @if (pacing(); as pacing) {
        <div class="pacing">
          <cx-ring [segments]="shares()" [size]="72" [width]="7" />
          <div class="grow">
            <p class="big">{{ pacing.smoothPercent.toFixed(1) }}<span class="unit">% smooth</span></p>
            <div class="kv">
              @for (row of pacingRows(); track row.label) {
                <i class="swatch" [style.background]="row.color"></i>
                <span class="name" [attr.title]="row.label">{{ row.label }}</span>
                <b>{{ row.seconds }}</b>
                <span class="share">{{ row.percent }}</span>
              }
            </div>
          </div>
        </div>
        <p class="caption">{{ spikes() }}</p>
      } @else {
        <p class="caption">Not available.</p>
      }
    </cx-card>

    <cx-card heading="Percentiles">
      <cx-segmented
        class="corner"
        label="Unit of the percentile bars"
        [options]="units"
        [selected]="unit()"
        (selectedChange)="unit.set($any($event))"
      />
      @if (bars().length > 0) {
        <cx-bar-list [items]="bars()" [label]="unit() === 'fps' ? 'Percentiles in frames per second' : 'Percentiles in milliseconds'" />
      } @else {
        <p class="caption">Not available.</p>
      }
    </cx-card>

    <cx-card heading="PC latency">
      @if (latency(); as latency) {
        <p class="big">{{ latency.averageMs.toFixed(1) }}<span class="unit">ms average</span></p>
      } @else {
        <p class="big none">n/a</p>
        <p class="reason">This capture carries no PC latency: older captures and some swap chains do not record it.</p>
      }
      <div class="kv">
        @if (latency(); as latency) {
          <i class="swatch" style="background: var(--cx-series-1)"></i>
          <span>P99</span>
          <b>{{ latency.p99Ms.toFixed(1) }} ms</b>
          <span></span>
        }
        <i class="swatch" style="background: var(--cx-series-3)"></i>
        <span>GPU busy</span>
        <b>{{ milliseconds(timings()?.gpuBusyMs) }}</b>
        <span></span>
        <i class="swatch" style="background: var(--cx-series-4)"></i>
        <span>Animation error</span>
        <b>{{ milliseconds(timings()?.animationErrorMs) }}</b>
        <span></span>
      </div>
      <p class="caption end">PresentMon PC latency, input to display</p>
    </cx-card>
  `,
  styles: `
    :host {
      display: grid;
      flex: none;
      grid-template-columns: 1.15fr 1.25fr 1fr;
      gap: var(--cx-space-4);
    }

    cx-card {
      position: relative;
    }

    /*
     * Three cards in a row of a narrow workspace leave the frame pacing no room for the names of
     * its shares. Two then share a row and the latency takes the next.
     */
    @container cx-workspace (max-width: 760px) {
      :host {
        grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
      }

      cx-card:last-child {
        grid-column: 1 / -1;
      }
    }

    :host(.refreshing) cx-card {
      opacity: 0.7;
      transition: opacity 120ms 150ms;
    }

    /* Beside the card's heading, which the card draws and which has no room for controls. */
    .corner {
      position: absolute;
      top: 6px;
      right: 8px;
    }

    a.corner {
      width: 24px;
      height: 24px;
    }

    .pacing {
      display: flex;
      align-items: center;
      gap: var(--cx-space-6);
    }

    .grow {
      flex: 1;
      min-width: 0;
    }

    .big {
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.15;
    }

    .big.none {
      color: var(--cx-text-faint);
    }

    .unit {
      margin-left: 3px;
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .kv {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto auto;
      gap: 5px 7px;
      align-items: center;
      margin-top: 6px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .kv b {
      color: var(--cx-text);
      white-space: nowrap;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-medium);
      text-align: right;
    }

    /* One line each, also in GNOME's wider font: a label cut short keeps its title. */
    .name {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .share {
      min-width: 2.9em;
      white-space: nowrap;
      color: var(--cx-text-faint);
      font-variant-numeric: tabular-nums;
      text-align: right;
    }

    .swatch {
      width: 8px;
      height: 8px;
      border-radius: 2px;
    }

    .caption,
    .reason {
      margin-top: var(--cx-space-4);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    .reason {
      margin-top: 2px;
    }

    .caption.end {
      margin-top: auto;
      padding-top: var(--cx-space-4);
    }
  `,
})
export class AnalysisCards {
  protected readonly store = inject(AnalysisStore);
  private readonly metrics = inject(MetricStore);

  protected readonly units = UNITS;
  protected readonly unit = signal<BarUnit>('fps');

  protected readonly pacing = computed(() => this.store.analysis()?.framePacing ?? null);
  protected readonly latency = computed(() => this.store.analysis()?.pcLatency ?? null);
  protected readonly timings = computed(() => this.store.analysis()?.timings ?? null);

  /** How the analysed time divides: smooth, stuttering, below the low-FPS threshold. */
  protected readonly shares = computed<readonly RingSegment[]>(() => {
    const pacing = this.pacing();

    return pacing
      ? [
          { percent: pacing.smoothPercent, color: 'var(--cx-good)' },
          { percent: pacing.stutterPercent, color: 'var(--cx-alert)' },
          { percent: pacing.lowFpsPercent, color: 'var(--cx-warn)' },
        ]
      : [];
  });

  protected readonly pacingRows = computed(() => {
    const pacing = this.pacing();
    const threshold = this.store.analysis()?.thresholds.stutteringThreshold;

    if (!pacing) {
      return [];
    }

    const row = (label: string, color: string, seconds: number | undefined, percent: number) => ({
      label,
      color,
      seconds: seconds === undefined ? '—' : `${seconds.toFixed(1)} s`,
      percent: `${percent.toFixed(1)} %`,
    });

    return [
      row('Smooth', 'var(--cx-good)', pacing.smoothSeconds, pacing.smoothPercent),
      row('Stuttering', 'var(--cx-alert)', pacing.stutterSeconds, pacing.stutterPercent),
      row(threshold ? `Low FPS < ${threshold}` : 'Low FPS', 'var(--cx-warn)', pacing.lowFpsSeconds, pacing.lowFpsPercent),
    ];
  });

  /** "3 spikes · largest 26.4 ms at 31.4 s". */
  protected readonly spikes = computed(() => {
    const pacing = this.pacing();

    if (!pacing) {
      return '';
    }

    const count = `${pacing.spikeCount} spike${pacing.spikeCount === 1 ? '' : 's'}`;
    const worst = pacing.worstSpike;

    return worst ? `${count} · largest ${worst.milliseconds.toFixed(1)} ms at ${worst.timeSeconds.toFixed(1)} s` : count;
  });

  /** The percentile bars in the unit chosen, under the names 1.x gives each statistic in it. */
  protected readonly bars = computed<readonly BarItem[]>(() => {
    const digits = this.metrics.digits();
    const inFrameTimes = this.unit() === 'ms';

    return (this.store.analysis()?.percentiles ?? []).map((metric) => {
      const value = inFrameTimes ? (metric.milliseconds ?? null) : (metric.value ?? null);

      return {
        label: inFrameTimes ? metric.millisecondsLabel || metric.label : metric.name || metric.label,
        value,
        text: formatValue(value, digits),
      };
    });
  });

  protected milliseconds(value: number | null | undefined): string {
    return value === null || value === undefined ? '—' : `${value.toFixed(1)} ms`;
  }
}
