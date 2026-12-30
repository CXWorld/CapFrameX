import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject, linkedSignal, signal } from '@angular/core';

import { AppSettings } from '../../core/settings/app-settings';
import { AnalysisSeriesDto } from '../../data-access/analysis-contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { ChartData, ChartSeries, ChartYAxis } from '../../visualization/chart';
import { ChartWindow } from '../../visualization/chart-window';
import { REFRESH_RATES } from '../../visualization/x-marks';
import { roundSeconds } from './analysis-location';
import { seriesUrl } from './analysis-requests';
import { AnalysisStore } from './analysis-store';

/** Which curve the workspace is showing. */
export type AnalysisTab = 'frametimes' | 'fps' | 'lshape' | 'distribution' | 'displaytimes' | 'inputlag';

/**
 * The tabs, in the order the mockup shows them. The last two are 1.x's synchronization view,
 * which 2.0 folds into the analysis (UI plan, section 4).
 */
export const ANALYSIS_TABS: readonly { readonly id: AnalysisTab; readonly label: string }[] = [
  { id: 'frametimes', label: 'Frame times' },
  { id: 'fps', label: 'FPS' },
  { id: 'lshape', label: 'L-shape' },
  { id: 'distribution', label: 'Distribution' },
  { id: 'displaytimes', label: 'Display times' },
  { id: 'inputlag', label: 'Input lag' },
];

/** The curves a tab draws over time, and so the columns it asks the service for. */
const TIME_TABS: Partial<Record<AnalysisTab, readonly string[]>> = {
  frametimes: ['frametimes'],
  fps: ['fps'],
  displaytimes: ['frametimes', 'displaychange'],
  inputlag: ['pclatency', 'inputlag'],
};

/** Whether a column holds a value anywhere: the service sends a column of gaps for one it lacks. */
function hasValues(values: readonly (number | null)[] | null | undefined): values is readonly (number | null)[] {
  return !!values && values.some((value) => value !== null);
}

/** How the y axis of a curve over time is scaled: from zero, or fitted to what is in view. */
export type YScale = 'full' | 'fit';

/**
 * The stutter threshold: a frame above it counts as stutter.
 *
 * The service's moving average times the service's stuttering factor - the rule its frame pacing
 * applies, drawn as 1.x's frame time chart draws it.
 */
export function stutterThreshold(movingAverage: ArrayLike<number>, factor: number): Float64Array {
  const threshold = new Float64Array(movingAverage.length);

  for (let index = 0; index < movingAverage.length; index++) {
    threshold[index] = movingAverage[index] * factor;
  }

  return threshold;
}

/** What the brush under the chart draws: the first curve of the tab, over the whole run. */
export interface Overview {
  readonly x: Float64Array;
  readonly values: Float64Array | readonly (number | null)[];
}

/**
 * The curves behind the chart, and which part of them is on screen.
 *
 * Only the curves that need the frame data are fetched, and only when their tab is showing: the
 * series of a ten-minute capture is a megabyte of numbers, and the L-shape and the distribution
 * already arrived with the analysis.
 *
 * The series is always the whole run. The analysis range is marked on it rather than cut out of it,
 * so the brush can show where the range lies and move it; zooming only changes `view`, never the
 * numbers.
 */
@Injectable({ providedIn: 'root' })
export class SeriesStore {
  private readonly library = inject(RecordLibraryStore);
  private readonly analysis = inject(AnalysisStore);
  private readonly settings = inject(AppSettings);

  /** Which curve is showing. */
  readonly tab = signal<AnalysisTab>('frametimes');

  /** Whether the tab draws over time, so that it has a brush and a range. */
  readonly overTime = computed(() => TIME_TABS[this.tab()] !== undefined);

  /** Whether the frame time chart draws 1.x's moving average. */
  readonly movingAverage = signal(true);

  /** Whether the frame time chart draws the stutter threshold. */
  readonly stutterLine = signal(true);

  /** How a curve over time is scaled. */
  readonly yScale = signal<YScale>('full');

  /** The scale the chart draws with: curves over time as chosen, the others fitted. */
  readonly yAxis = computed<ChartYAxis>(() => (this.overTime() && this.yScale() === 'full' ? 'zero' : 'fit'));

  /** The columns the tab needs: the moving average only while one of its lines is on. */
  private readonly kinds = computed<readonly string[] | undefined>(() => {
    const kinds = TIME_TABS[this.tab()];

    return kinds && this.tab() === 'frametimes' && (this.movingAverage() || this.stutterLine())
      ? [...kinds, 'movingaverage']
      : kinds;
  });

  /**
   * The stretch of the run on screen; `null` is all of it.
   *
   * It starts where the analysis range is - a link to a range opens on it - and returns there
   * whenever the record, the run or the range change.
   */
  readonly view = linkedSignal<string, ChartWindow | null>({
    source: () => {
      const range = this.analysis.range();

      return `${this.library.selectedId()}|${this.analysis.run()}|${range?.start}|${range?.end}`;
    },
    computation: () => this.analysis.range(),
  });

  private readonly request = computed(() => {
    const id = this.library.selectedId();
    const kinds = this.kinds();

    return id === null || !kinds ? undefined : seriesUrl(id, this.analysis.run(), kinds);
  });

  private readonly series = httpResource<AnalysisSeriesDto>(() => this.request());

  /** Whether the curve is still on its way. */
  readonly loading = computed(() => this.series.isLoading() || this.analysis.loading());

  private readonly response = computed(() => (this.series.hasValue() ? this.series.value() : null));

  /** What to draw for the tab that is showing. */
  readonly chart = computed<ChartData | null>(() => {
    switch (this.tab()) {
      case 'frametimes':
        return this.frametimeChart();
      case 'fps':
        return this.fromSeries('fps', 'FPS', 'fps');
      case 'displaytimes':
        return this.displayChart();
      case 'inputlag':
        return this.inputLagChart();
      case 'lshape':
        return this.settings.lShapeOfFps() ? this.fromPoints('lShape', 'FPS', '%', 'fps') : this.fromPoints('lShape', 'Frame time', '%', 'ms');
      default:
        return withRefreshRates(this.fromPoints('distribution', 'Share of the time', 'ms', '%'));
    }
  });

  /**
   * Why the open tab has nothing to draw, where the capture lacks what it needs; `null` while it
   * may still arrive or where nothing is missing.
   */
  readonly missing = computed<string | null>(() => {
    const runs = this.analysedRuns();

    if (runs.length === 0) {
      return null;
    }

    switch (this.tab()) {
      case 'displaytimes':
        return runs.every((run) => run.hasDisplayChange)
          ? null
          : 'This capture has no display times: it was recorded without the time between display changes.';
      case 'inputlag': {
        const response = this.response();

        return !response || runs.some((run) => run.hasPcLatency) || hasValues(response.inputLag)
          ? null
          : 'This capture carries neither PresentMon\'s PC latency nor the present and display times the input lag estimate is made of.';
      }
      default:
        return null;
    }
  });

  private readonly analysedRuns = computed(() => {
    const runs = this.analysis.runs();
    const run = this.analysis.run();

    return run === null ? runs : runs.filter((candidate) => candidate.index === run);
  });

  /** The whole run, small, for the brush. */
  readonly overview = computed<Overview | null>(() => {
    const chart = this.chart();

    return this.overTime() && chart && chart.series.length > 0
      ? { x: chart.x as Float64Array, values: chart.series[0].values }
      : null;
  });

  /** The worst spike, to point at on the frame time curve. */
  readonly marker = computed(() => {
    const spike = this.analysis.pacing()?.worstSpike;

    return this.tab() === 'frametimes' && spike
      ? { x: spike.timeSeconds, y: spike.milliseconds, label: `${Math.round(spike.milliseconds)} ms spike` }
      : null;
  });

  /** Whether the stretch on screen differs from the analysis range, so it could become it. */
  readonly viewIsNewRange = computed(() => {
    const view = this.view();
    const range = this.analysis.range();

    return (
      view !== null &&
      (range === null || roundSeconds(view.start) !== roundSeconds(range.start) || roundSeconds(view.end) !== roundSeconds(range.end))
    );
  });

  /** Opens another curve. */
  show(tab: AnalysisTab): void {
    this.tab.set(tab);
  }

  /** Shows another stretch of the run, without touching the numbers. */
  setView(view: ChartWindow | null): void {
    this.view.set(view);
  }

  /**
   * The frame times, with the moving average and the stutter threshold where they are on and
   * have arrived. Drawn in that order, so the threshold lies over the curve it judges.
   */
  private frametimeChart(): ChartData | null {
    const chart = this.fromSeries('frametimes', 'Frame time', 'ms');
    const average = this.response()?.movingAverage;
    const factor = this.analysis.analysis()?.thresholds.stutteringFactor;

    if (!chart || !average) {
      return chart;
    }

    const extra: ChartSeries[] = [];

    if (this.movingAverage()) {
      extra.push({ label: 'Moving average', values: Float64Array.from(average), color: 'text-muted', width: 1.5 });
    }

    if (this.stutterLine() && factor) {
      extra.push({
        label: 'Stutter threshold',
        values: stutterThreshold(average, factor),
        color: 'alert',
        dash: [5, 4],
        width: 1.2,
        tag: `Stutter threshold · ${factor} × average`,
      });
    }

    return { ...chart, series: [...chart.series, ...extra] };
  }

  /** Frame times beside display times, as 1.x's synchronization view drew them. */
  private displayChart(): ChartData | null {
    const chart = this.fromSeries('frametimes', 'Frame time', 'ms');
    const display = this.response()?.displayChange;

    return chart && hasValues(display)
      ? { ...chart, series: [...chart.series, { label: 'Display time', values: display, color: 'series-2' }] }
      : null;
  }

  /**
   * PresentMon's PC latency where the capture has it, and 1.x's input lag estimate between its
   * bounds where the capture has the present and display times it is made of.
   */
  private inputLagChart(): ChartData | null {
    const response = this.response();

    if (!response) {
      return null;
    }

    const series: ChartSeries[] = [];

    if (hasValues(response.pcLatency)) {
      series.push({ label: 'PC latency', values: response.pcLatency, color: 'series-1' });
    }

    if (hasValues(response.inputLag)) {
      series.push({ label: 'Input lag estimate', values: response.inputLag, color: 'series-3', width: 1.4 });

      if (response.inputLagUpperBound) {
        series.push({ label: 'Upper bound', values: response.inputLagUpperBound, color: 'text-faint', dash: [3, 3], width: 1 });
      }

      if (response.inputLagLowerBound) {
        series.push({ label: 'Lower bound', values: response.inputLagLowerBound, color: 'text-faint', dash: [3, 3], width: 1 });
      }
    }

    return series.length > 0 ? { x: Float64Array.from(response.time), series, xUnit: 's', yUnit: 'ms' } : null;
  }

  private fromSeries(kind: 'frametimes' | 'fps', label: string, unit: string): ChartData | null {
    const response = this.response();
    const values = response?.[kind];

    if (!response || !values) {
      return null;
    }

    return {
      x: Float64Array.from(response.time),
      series: [{ label, values: Float64Array.from(values) }],
      xUnit: 's',
      yUnit: unit,
    };
  }

  private fromPoints(key: 'lShape' | 'distribution', label: string, xUnit: string, yUnit: string): ChartData | null {
    const points = this.analysis.analysis()?.[key];

    if (!points || points.length === 0) {
      return null;
    }

    return {
      x: Float64Array.from(points.map((point) => point.x)),
      series: [{ label, values: Float64Array.from(points.map((point) => point.y)) }],
      xUnit,
      yUnit,
    };
  }
}

/** Where a display of 60 Hz and the like would have its frames. */
function withRefreshRates(chart: ChartData | null): ChartData | null {
  return chart && { ...chart, marks: REFRESH_RATES };
}
