import { ChangeDetectionStrategy, Component, computed, inject, input, signal, viewChild } from '@angular/core';

import { AppSettings } from '../../core/settings/app-settings';
import { ChartBrush } from '../../visualization/brush';
import { PlotBox } from '../../visualization/chart-window';
import { MultiChart, MultiChartData, MultiChartSeries } from '../../visualization/multi-chart';
import { REFRESH_RATES } from '../../visualization/x-marks';
import { ComparisonData, ComparisonEntry } from './comparison-data';
import { ComparisonState } from './comparison-state';

/** What a chart card draws. */
export type ComparisonChartKind = 'frametimes' | 'lshape' | 'distribution';

const HEADINGS: Record<ComparisonChartKind, string> = {
  frametimes: 'Frame times',
  lshape: 'L-shape',
  distribution: 'Distribution',
};

/**
 * One chart of the comparison, in a card: a curve per charted capture in its colour, with the
 * legend in the card's heading as the mockup draws it.
 *
 * - **Frame times** over the time of each capture, or the frame rate, with the brush under it on
 *   the tab of its own: the brush and a drag across the chart zoom, the range every number is cut
 *   to is washed out around, as in the analysis view. The frames are the record's own series.
 * - **L-shape**: the frame time at each percentile, or the frame rate, as the settings say, from each
 *   record's analysis, so it follows the range.
 * - **Distribution**: the share of the time spent at each frame time, from the analysis as well.
 */
@Component({
  selector: 'cx-comparison-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ChartBrush, MultiChart],
  host: { class: 'cx-comparison-chart' },
  template: `
    <header class="head">
      <h4>{{ heading() }}</h4>
      <ul class="legend" aria-label="Legend">
        @for (entry of data.charted(); track entry.id) {
          <li [attr.title]="entry.name"><i [style.background]="entry.color" aria-hidden="true"></i>{{ entry.name }}</li>
        }
        @if (hidden() > 0) {
          <li class="more">+{{ hidden() }} in the table</li>
        }
      </ul>
    </header>

    <div class="plot">
      @if (chart(); as chart) {
        <cx-multi-chart
          [data]="chart"
          [view]="overTime() ? data.view() : null"
          [range]="overTime() ? state.range() : null"
          (viewChange)="data.view.set($event)"
          (plotBox)="box.set($event)"
        />
      } @else {
        <p class="placeholder">{{ placeholder() }}</p>
      }
    </div>

    @if (brush() && overview(); as overview) {
      <div class="brush-row">
        <cx-chart-brush
          [style.margin-left.px]="box().left"
          [style.width.px]="box().width || null"
          label="Overview of the longest capture"
          [x]="overview.x"
          [values]="overview.values"
          [view]="data.view()"
          [range]="state.range()"
          (viewChange)="data.view.set($event)"
        />
      </div>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-width: 0;
      min-height: 0;
      padding: var(--cx-space-5) var(--cx-space-6) var(--cx-space-3);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .head {
      display: flex;
      flex: none;
      align-items: baseline;
      gap: var(--cx-space-5);
      min-width: 0;
      margin-bottom: var(--cx-space-3);
    }

    h4 {
      flex: none;
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .legend {
      display: flex;
      flex: 1;
      flex-wrap: wrap;
      justify-content: flex-end;
      gap: 2px 14px;
      min-width: 0;
      margin: 0;
      padding: 0;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      list-style: none;
    }

    .legend li {
      overflow: hidden;
      max-width: min(100%, 420px);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .legend i {
      display: inline-block;
      width: 10px;
      height: 3px;
      margin-right: 5px;
      border-radius: 2px;
      vertical-align: middle;
    }

    .legend .more {
      color: var(--cx-text-faint);
    }

    .plot {
      display: flex;
      flex: 1;
      align-items: center;
      justify-content: center;
      min-height: 0;
    }

    cx-multi-chart {
      width: 100%;
      height: 100%;
    }

    .brush-row {
      flex: none;
      padding-top: var(--cx-space-2);
    }

    .placeholder {
      max-width: 52ch;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
      text-align: center;
    }
  `,
})
export class ComparisonChart {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);
  private readonly settings = inject(AppSettings);

  /** Which chart. */
  readonly kind = input.required<ComparisonChartKind>();

  /** Whether the overview under it zooms and pans: on the tab of its own. */
  readonly brush = input(false);

  /** Where the chart draws, so the brush lines up with the plot rather than with the axis labels. */
  protected readonly box = signal<PlotBox>({ left: 48, width: 0 });

  protected readonly overTime = computed(() => this.kind() === 'frametimes');

  /** What the chart is called: its card's heading, and the title of its picture. */
  readonly heading = computed(() => {
    const kind = this.kind();
    const heading = kind === 'frametimes' && this.state.curve() === 'fps' ? 'Frame rate' : HEADINGS[kind];

    // A picture leaves the page without the source beside it.
    return this.data.samples() === 'presents' ? heading : heading === HEADINGS.frametimes ? 'Display times' : `${heading}, display changes`;
  });

  private readonly drawn = viewChild(MultiChart);

  /** Whether there are curves on screen to take a picture of. */
  readonly drawable = computed(() => this.chart() !== null && this.drawn() !== undefined);

  /** The chart as a PNG, under its heading and a legend; `null` while nothing is drawn. */
  picture(): Promise<Blob | null> {
    return this.drawn()?.toPng(this.heading()) ?? Promise.resolve(null);
  }

  /** The captures the charts leave to the table. */
  protected readonly hidden = computed(() => this.data.entries().length - this.data.charted().length);

  /**
   * What the chart draws.
   *
   * Equal as long as the arrays, labels and colours are: the entries are rebuilt whenever an
   * analysis arrives, and a chart of a hundred thousand points per curve is not rebuilt for that.
   */
  protected readonly chart = computed<MultiChartData | null>(
    () => {
      const kind = this.kind();

      // All curves at once: eight captures arrive one after another, and a chart of up to a
      // million points rebuilt for each of them would spend the time the last one is waited for.
      if (kind === 'frametimes' && this.data.curvesLoading()) {
        return null;
      }

      const series = kind === 'frametimes' ? this.overTimeSeries() : this.analysisSeries(kind);

      if (series.length === 0) {
        return null;
      }

      return kind === 'frametimes'
        ? { series, xUnit: 's', yUnit: this.state.curve() === 'fps' ? 'fps' : 'ms' }
        : kind === 'lshape'
          ? { series, xUnit: '%', yUnit: this.settings.lShapeOfFps() ? 'fps' : 'ms', digits: 2 }
          : { series, xUnit: 'ms', yUnit: '%', digits: 2, marks: REFRESH_RATES };
    },
    { equal: sameChart },
  );

  /** The longest capture's curve, under the chart, to zoom and pan with. */
  protected readonly overview = computed(() => {
    const curves = this.data.curves();
    let longest = curves[0];

    for (const curve of curves) {
      if (curve.time.length > 0 && curve.time[curve.time.length - 1] > (longest.time.at(-1) ?? 0)) {
        longest = curve;
      }
    }

    return longest ? { x: longest.time, values: longest.frametimes } : null;
  });

  protected readonly placeholder = computed(() => {
    if (this.kind() === 'frametimes' ? this.data.curvesLoading() : this.data.charted().some((entry) => entry.loading)) {
      return 'Loading…';
    }

    return 'These captures have nothing to draw here.';
  });

  private overTimeSeries(): MultiChartSeries[] {
    const fps = this.state.curve() === 'fps';

    return this.data.curves().map((curve) => ({
      label: curve.entry.name,
      color: curve.entry.colorToken,
      x: curve.time,
      y: fps ? curve.fps : curve.frametimes,
    }));
  }

  private analysisSeries(kind: 'lshape' | 'distribution'): MultiChartSeries[] {
    return this.data.charted().flatMap((entry: ComparisonEntry) => {
      const points = (kind === 'lshape' ? entry.analysis?.lShape : entry.analysis?.distribution) ?? [];

      return points.length === 0
        ? []
        : [
            {
              label: entry.name,
              color: entry.colorToken,
              x: Float64Array.from(points, (point) => point.x),
              y: Float64Array.from(points, (point) => point.y),
            },
          ];
    });
  }
}

/** Whether two charts would draw the same: the same arrays, labels, colours and units. */
function sameChart(a: MultiChartData | null, b: MultiChartData | null): boolean {
  if (a === null || b === null) {
    return a === b;
  }

  return (
    a.xUnit === b.xUnit &&
    a.yUnit === b.yUnit &&
    a.series.length === b.series.length &&
    a.series.every((series, at) => {
      const other = b.series[at];

      return series.label === other.label && series.color === other.color && sameValues(series.x, other.x) && sameValues(series.y, other.y);
    })
  );
}

/** The same array, or a short one with the same values: an analysis read again draws nothing new. */
function sameValues(a: Float64Array, b: Float64Array): boolean {
  if (a === b) {
    return true;
  }

  if (a.length !== b.length || a.length > 4096) {
    return false;
  }

  return a.every((value, at) => value === b[at]);
}
