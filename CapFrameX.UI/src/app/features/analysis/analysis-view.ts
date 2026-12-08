import { ChangeDetectionStrategy, Component, computed, inject, viewChild } from '@angular/core';

import { RecordLibrary } from '../../library/record-library';
import { Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { AnalysisCards } from './analysis-cards';
import { AnalysisChart } from './analysis-chart';
import { AnalysisChips } from './analysis-chips';
import { AnalysisHeader } from './analysis-header';
import { AnalysisNavigator } from './analysis-navigator';
import { AnalysisStore } from './analysis-store';
import { ChartToolbar } from './chart-toolbar';
import { ExportMenu } from './export-menu';
import { MetricTiles } from './metric-tiles';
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
  imports: [
    AnalysisCards,
    AnalysisChart,
    AnalysisChips,
    AnalysisHeader,
    ChartToolbar,
    ExportMenu,
    MetricTiles,
    RecordLibrary,
    Tabs,
    Workspace,
  ],
  providers: [AnalysisNavigator],
  host: { class: 'cx-analysis-view' },
  template: `
    <cx-record-library />

    <cx-workspace>
      @if (record()) {
        <cx-analysis-header>
          <cx-export-menu [chart]="chart()" />
        </cx-analysis-header>

        @if (store.chips().length > 0) {
          <cx-analysis-chips />
        }

        <div class="tab-row">
          <cx-tabs
            [tabs]="tabs"
            [selected]="series.tab()"
            label="Analysis charts"
            (selectedChange)="series.show(asTab($event))"
          />
          <cx-chart-toolbar />
        </div>

        <cx-analysis-chart />

        <cx-metric-tiles />

        <cx-analysis-cards />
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

    /* The toolbar sits at the end of the tab row, over the line under the tabs, as in the mockup. */
    .tab-row {
      position: relative;
      flex: none;
    }

    cx-chart-toolbar {
      position: absolute;
      right: 0;
      bottom: 5px;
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

  protected readonly record = computed(() => this.store.detail());

  private readonly chartCard = viewChild(AnalysisChart);

  /** The chart on screen, for the export of its picture. */
  protected readonly chart = computed(() => this.chartCard()?.current());

  constructor() {
    // Created with the view and gone with it: the URL is only followed while the route is open.
    inject(AnalysisNavigator);
  }

  /** Used by the tabs' output, which carries a plain string. */
  protected asTab(id: string): AnalysisTab {
    return id as AnalysisTab;
  }
}
