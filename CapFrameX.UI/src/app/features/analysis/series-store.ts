import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject, linkedSignal, signal } from '@angular/core';

import { SeriesResponse } from '../../data-access/contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { ChartData } from '../../visualization/chart';
import { ChartWindow } from '../../visualization/chart-window';
import { roundSeconds } from './analysis-location';
import { seriesUrl } from './analysis-requests';
import { AnalysisStore } from './analysis-store';

/** Which curve the workspace is showing. */
export type AnalysisTab = 'frametimes' | 'fps' | 'lshape' | 'distribution';

/** The tabs, in the order the mockup shows them. */
export const ANALYSIS_TABS: readonly { readonly id: AnalysisTab; readonly label: string }[] = [
  { id: 'frametimes', label: 'Frame times' },
  { id: 'fps', label: 'FPS' },
  { id: 'lshape', label: 'L-shape' },
  { id: 'distribution', label: 'Distribution' },
];

/** The curves a tab draws over time, and so the columns it asks the service for. */
const TIME_TABS: Partial<Record<AnalysisTab, readonly string[]>> = {
  frametimes: ['frametimes'],
  fps: ['fps'],
};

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

  /** Which curve is showing. */
  readonly tab = signal<AnalysisTab>('frametimes');

  /** Whether the tab draws over time, so that it has a brush and a range. */
  readonly overTime = computed(() => TIME_TABS[this.tab()] !== undefined);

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
    const kinds = TIME_TABS[this.tab()];

    return id === null || !kinds ? undefined : seriesUrl(id, this.analysis.run(), kinds);
  });

  private readonly series = httpResource<SeriesResponse>(() => this.request());

  /** Whether the curve is still on its way. */
  readonly loading = computed(() => this.series.isLoading() || this.analysis.loading());

  private readonly response = computed(() => (this.series.hasValue() ? this.series.value() : null));

  /** What to draw for the tab that is showing. */
  readonly chart = computed<ChartData | null>(() => {
    switch (this.tab()) {
      case 'frametimes':
        return this.fromSeries('frametimes', 'Frame time', 'ms');
      case 'fps':
        return this.fromSeries('fps', 'FPS', 'fps');
      case 'lshape':
        return this.fromPoints('lShape', 'Frame time', '%', 'ms');
      default:
        return this.fromPoints('distribution', 'Share of the time', 'ms', '%');
    }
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
