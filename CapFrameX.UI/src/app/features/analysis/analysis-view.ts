import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { RecordLibrary } from '../../library/record-library';
import { RecordLibraryStore } from '../../library/record-library-store';
import { Card } from '../../ui/card/card';
import { Chip } from '../../ui/chip/chip';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Ring, RingSegment } from '../../ui/ring/ring';
import { StatTile } from '../../ui/stat-tile/stat-tile';
import { Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { AnalysisChart } from './analysis-chart';
import { formatCaptured, formatDuration, formatFrames, formatRange } from './analysis-format';
import { AnalysisNavigator } from './analysis-navigator';
import { AnalysisStore } from './analysis-store';
import { ANALYSIS_TABS, AnalysisTab, SeriesStore } from './series-store';

/**
 * The analysis workspace: what one capture says about itself.
 *
 * The chart, the tiles, the chips, the frame pacing and the latency card all read the service's
 * own analysis, so the numbers are the ones the desktop application computes. Which record, run
 * and range they are for is in the URL (`AnalysisNavigator`).
 */
@Component({
  selector: 'cx-analysis-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [AnalysisChart, Card, Chip, Icon, PageHeader, RecordLibrary, Ring, StatTile, Tabs, Workspace],
  providers: [AnalysisNavigator],
  host: { class: 'cx-analysis-view' },
  template: `
    <cx-record-library />

    <cx-workspace>
      @if (record(); as open) {
        <cx-page-header [heading]="open.summary.gameName || open.summary.name">
          <p class="subheading" cxSubheading>
            <span>{{ subheading() }}</span>
            @if (store.range(); as range) {
              <span class="range">
                Range {{ rangeText() }}
                <button
                  type="button"
                  class="cx-icon-button reset"
                  aria-label="Reset the analysis range"
                  title="Analyse the whole run again"
                  (click)="navigator.resetRange()"
                >
                  <cx-icon name="x" [size]="13" />
                </button>
              </span>
            }
          </p>

          <div class="actions">
            <button
              type="button"
              class="cx-button"
              [disabled]="!series.viewIsNewRange()"
              title="Compute every number for the part of the run on screen"
              (click)="setRange()"
            >
              Set as analysis range
            </button>
          </div>
        </cx-page-header>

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
          (selectedChange)="series.show(asTab($event))"
        />

        <cx-analysis-chart />

        <div class="tiles" [class.refreshing]="store.refreshing()">
          @for (metric of store.metrics(); track metric.key) {
            <cx-stat-tile [label]="metric.label" [value]="metric.value" [unit]="metric.unit" [digits]="1" />
          }
        </div>

        <div class="cards" [class.refreshing]="store.refreshing()">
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

    .subheading {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .range {
      display: inline-flex;
      align-items: center;
      gap: 2px;
      color: var(--cx-text-accent);
      font-weight: var(--cx-weight-medium);
    }

    .range::before {
      margin-right: 4px;
      color: var(--cx-text-muted);
      font-weight: var(--cx-weight-normal);
      content: '·';
    }

    .reset {
      width: 18px;
      height: 18px;
    }

    .actions {
      display: flex;
      flex: none;
      gap: 6px;
    }

    .chips {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      gap: var(--cx-space-2);
    }

    .tiles {
      display: grid;
      flex: none;
      grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
      gap: var(--cx-space-4);
    }

    /* New numbers are on their way: the old ones stay, a little fainter, rather than blinking out. */
    .refreshing {
      opacity: 0.6;
      transition: opacity 120ms 150ms;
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
  protected readonly navigator = inject(AnalysisNavigator);
  protected readonly tabs = ANALYSIS_TABS;

  private readonly library = inject(RecordLibraryStore);

  protected readonly record = computed(() => this.store.detail());

  protected readonly rangeText = computed(() => {
    const range = this.store.range();

    return range ? formatRange(range) : '';
  });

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

  /** "Captured today at 16:10 · 60.0 s · 8,538 frames", for the run being analysed. */
  protected readonly subheading = computed(() => {
    const detail = this.record();

    if (!detail) {
      return '';
    }

    const run = this.store.run();
    const shown = run === null ? null : this.store.runs()[run];
    const duration = shown?.durationSeconds ?? detail.summary.durationSeconds;
    const frames = shown?.frameCount ?? detail.summary.frameCount;
    const summary = this.library.selected() ?? detail.summary;

    return [`Captured ${formatCaptured(summary.createdAt)}`, formatDuration(duration), formatFrames(frames)].join(' · ');
  });

  protected setRange(): void {
    const view = this.series.view();

    if (view) {
      this.navigator.setRange(view);
    }
  }

  /** Used by the tabs' output, which carries a plain string. */
  protected asTab(id: string): AnalysisTab {
    return id as AnalysisTab;
  }
}
