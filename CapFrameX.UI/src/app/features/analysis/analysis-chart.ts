import { ChangeDetectionStrategy, Component, computed, inject, signal, viewChild } from '@angular/core';

import { ChartBrush } from '../../visualization/brush';
import { Chart, ChartYAxis } from '../../visualization/chart';
import { PlotBox } from '../../visualization/chart-window';
import { AnalysisStore } from './analysis-store';
import { SeriesStore } from './series-store';

/**
 * The chart card: the curve of the open tab and, for a curve over time, the brush under it.
 *
 * The brush and a drag across the chart both change what is on screen and nothing else; the
 * header's "Set as analysis range" turns that into numbers. The analysis range is washed out
 * around on both, so it stays visible however far one zooms out.
 */
@Component({
  selector: 'cx-analysis-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Chart, ChartBrush],
  host: { class: 'cx-analysis-chart' },
  template: `
    <div class="plot">
      @if (series.chart(); as chart) {
        <cx-chart
          [data]="chart"
          [marker]="series.marker()"
          [yAxis]="yAxis()"
          [view]="series.overTime() ? series.view() : null"
          [range]="series.overTime() ? store.range() : null"
          (viewChange)="series.setView($event)"
          (plotBox)="box.set($event)"
        />
      } @else if (series.loading()) {
        <p class="placeholder">Loading…</p>
      } @else {
        <p class="placeholder">This capture has nothing to draw here.</p>
      }
    </div>

    @if (series.overview(); as overview) {
      <div class="brush-row">
        <cx-chart-brush
          [style.margin-left.px]="box().left"
          [style.width.px]="box().width || null"
          label="Capture overview"
          [x]="overview.x"
          [values]="overview.values"
          [view]="series.view()"
          [range]="store.range()"
          (viewChange)="series.setView($event)"
        />
      </div>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
      overflow: hidden;
    }

    .plot {
      display: flex;
      align-items: center;
      justify-content: center;
      height: 214px;
      padding: var(--cx-space-3) var(--cx-space-3) var(--cx-space-1);
    }

    cx-chart {
      width: 100%;
      height: 100%;
    }

    /* The same inset as the plot, so the brush's own offset can be the plot's. */
    .brush-row {
      flex: none;
      padding: 2px var(--cx-space-3) var(--cx-space-3);
    }

    .placeholder {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }
  `,
})
export class AnalysisChart {
  protected readonly store = inject(AnalysisStore);
  protected readonly series = inject(SeriesStore);

  /** Where the chart draws, so the brush lines up with the plot rather than with the axis labels. */
  protected readonly box = signal<PlotBox>({ left: 56, width: 0 });

  private readonly chart = viewChild(Chart);

  /**
   * Frame times and frame rate are read against zero; the L-shape and the distribution are fitted.
   * A percentile curve forced to start at zero wastes most of its height on empty space.
   */
  protected readonly yAxis = computed<ChartYAxis>(() => (this.series.overTime() ? 'zero' : 'fit'));

  /** The chart on screen, for an export of its picture. */
  current(): Chart | undefined {
    return this.chart();
  }
}
