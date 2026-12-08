import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Card } from '../../ui/card/card';
import { Chip } from '../../ui/chip/chip';
import { PageHeader } from '../../ui/page-header/page-header';
import { Ring, RingSegment } from '../../ui/ring/ring';
import { StatTile } from '../../ui/stat-tile/stat-tile';
import { Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { Chart } from '../../visualization/chart';
import { AnalysisStore } from './analysis-store';
import { ANALYSIS_TABS, AnalysisTab, SeriesStore } from './series-store';
import { RecordLibrary } from '../../library/record-library';
import { RecordLibraryStore } from '../../library/record-library-store';

/**
 * The analysis workspace: what one capture says about itself.
 *
 * The chart, the tiles, the chips, the frame pacing and the latency card all read the service's
 * own analysis, so the numbers are the ones the desktop application computes.
 */
@Component({
  selector: 'cx-analysis-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Chart, Chip, PageHeader, RecordLibrary, Ring, StatTile, Tabs, Workspace],
  host: { class: 'cx-analysis-view' },
  template: `
    <cx-record-library />

    <cx-workspace>
      @if (record(); as open) {
        <cx-page-header [heading]="open.summary.gameName || open.summary.name" [subheading]="subheading()" />

        @if (store.chips().length > 0) {
          <div class="chips">
            @for (chip of store.chips(); track chip.key) {
              <cx-chip>{{ chip.label }}</cx-chip>
            }
          </div>
        }

        <cx-tabs
          [tabs]="tabs"
          [selected]="series.tab()"
          label="Analysis charts"
          (selectedChange)="series.show($any($event))"
        />

        <div class="chart-slot">
          @if (series.chart(); as chart) {
            <cx-chart [data]="chart" [marker]="series.marker()" [zeroBased]="zeroBased()" />
          } @else if (series.loading()) {
            <p class="placeholder">Loading…</p>
          } @else {
            <p class="placeholder">This capture has nothing to draw here.</p>
          }
        </div>

        <div class="tiles">
          @for (metric of store.metrics(); track metric.key) {
            <cx-stat-tile [label]="metric.label" [value]="metric.value" [unit]="metric.unit" />
          }
        </div>

        <div class="cards">
          <cx-card heading="Frame pacing">
            @if (store.pacing(); as pacing) {
              <div class="pacing">
                <cx-ring [segments]="shares()" />
                <div>
                  <p class="big">
                    {{ pacing.smoothPercent.toFixed(1) }}<span class="unit">% smooth</span>
                  </p>
                  <p class="sub">
                    {{ pacing.stutterPercent.toFixed(1) }}% stutter ·
                    {{ pacing.lowFpsPercent.toFixed(1) }}% low fps ·
                    {{ pacing.spikeCount }} spike{{ pacing.spikeCount === 1 ? '' : 's' }}
                  </p>
                </div>
              </div>
            } @else {
              <p class="sub">Not available.</p>
            }
          </cx-card>

          <cx-card heading="PC latency">
            @if (store.latency(); as latency) {
              <p class="big">{{ latency.averageMs.toFixed(1) }}<span class="unit">ms</span></p>
              <p class="sub">PresentMon PC latency, input to display</p>
            } @else {
              <p class="sub">This capture does not carry latency.</p>
            }
          </cx-card>
        </div>
      } @else if (store.loading()) {
        <p class="empty">Loading…</p>
      } @else {
        <p class="empty">Select a capture to analyse it.</p>
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .chips {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      gap: var(--cx-space-2);
    }

    /* The chart sits on a card of its own, like the tiles under it. */
    .chart-slot {
      display: flex;
      flex: none;
      align-items: center;
      justify-content: center;
      height: 250px;
      padding: var(--cx-space-3) var(--cx-space-3) var(--cx-space-2);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }

    cx-chart {
      width: 100%;
      height: 100%;
    }

    .tiles {
      display: grid;
      flex: none;
      grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
      gap: var(--cx-space-4);
    }

    .cards {
      display: grid;
      flex: none;
      grid-template-columns: 1.3fr 1fr;
      gap: var(--cx-space-4);
    }

    .pacing {
      display: flex;
      align-items: center;
      gap: var(--cx-space-6);
    }

    .big {
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.2;
    }

    .unit {
      margin-left: 4px;
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .sub {
      margin-top: 3px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .empty {
      margin: auto;
      color: var(--cx-text-faint);
    }
  `,
})
export class AnalysisView {
  protected readonly store = inject(AnalysisStore);
  protected readonly series = inject(SeriesStore);
  protected readonly tabs = ANALYSIS_TABS;

  private readonly library = inject(RecordLibraryStore);

  /**
   * Frame times and frame rate are read against zero; the L-shape and the distribution are not.
   * A percentile curve forced to start at zero wastes most of its height on empty space.
   */
  protected readonly zeroBased = computed<boolean>(() => {
    const tab: AnalysisTab = this.series.tab();

    return tab === 'frametimes' || tab === 'fps';
  });

  protected readonly record = computed(() => this.store.detail());

  /** How the capture's time divides: smooth, stuttering, below the low-FPS threshold. */
  protected readonly shares = computed<readonly RingSegment[]>(() => {
    const pacing = this.store.pacing();

    if (!pacing) {
      return [];
    }

    return [
      { percent: pacing.smoothPercent, color: 'var(--cx-good)' },
      { percent: pacing.stutterPercent, color: 'var(--cx-alert)' },
      { percent: pacing.lowFpsPercent, color: 'var(--cx-warn)' },
    ];
  });

  protected readonly subheading = computed(() => {
    const summary = this.library.selected();

    if (!summary) {
      return '';
    }

    const when = new Date(summary.createdAt).toLocaleString();
    const runs = `${summary.runCount} run${summary.runCount === 1 ? '' : 's'}`;

    return `Analysis · captured ${when} · ${runs}`;
  });
}
