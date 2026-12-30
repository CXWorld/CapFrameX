import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';

import { AnalysisDetailsDto, AnalysisSeriesDto, MetricInfoDto } from '../../data-access/analysis-contracts';
import { ComparisonClient } from '../../data-access/comparison-client';
import { RecordDetailDto, RecordSummaryDto } from '../../data-access/contracts';
import { RecordEditor } from '../../library/record-editor';
import { RecordLibraryStore } from '../../library/record-library-store';
import { ChartWindow } from '../../visualization/chart-window';
import { contextValue, distinctNames, formatDate, formatFrames, labelOf } from './comparison-labels';
import { analysisAddress, detailAddress, round, seriesAddress } from './comparison-requests';
import { sortEntries } from './comparison-sort';
import { ComparisonState, FrameSamples } from './comparison-state';
import { KeyedRequests } from './keyed-requests';

/** How many series colours there are, and so how many captures a chart draws. */
export const SERIES_COLORS = 8;

/** The frames of one capture, as typed arrays a chart takes without copying. */
export interface CaptureCurve {
  readonly entry: ComparisonEntry;

  /** Seconds from the start of the capture, one per frame. */
  readonly time: Float64Array;

  /** Milliseconds between two presents, or between two display changes where the comparison is of those. */
  readonly frametimes: Float64Array;

  /** Their reciprocal, frames per second. */
  readonly fps: Float64Array;
}

/** One chosen capture, as every part of the comparison shows it. */
export interface ComparisonEntry {
  readonly id: string;

  /** Its place in the order the records were chosen, from zero. */
  readonly order: number;

  /** Its series colour as a token name (`series-3`), for a canvas, and as a CSS value. */
  readonly colorToken: string;
  readonly color: string;

  readonly summary: RecordSummaryDto;

  /** What the capture recorded about itself, once read. */
  readonly detail: RecordDetailDto | null;

  /** What it is called in this comparison. */
  readonly label: string;

  /** What it is called where nothing but the name tells it from the others, as in a legend: the label, and more where another has the same. */
  readonly name: string;

  /** The game it is of. */
  readonly game: string;

  /** The line under the label: the game where the captures are of several, when, how many frames. */
  readonly meta: string;

  /** Its numbers, once read; the ones before a change while the new ones are on their way. */
  readonly analysis: AnalysisDetailsDto | null;

  /** The value of each of the comparison's metrics, in their order; null where there is none. */
  readonly values: readonly (number | null)[];

  /** The share of the time lost to stutters, in percent. */
  readonly stutter: number | null;

  /** Whether its numbers are on their way. */
  readonly loading: boolean;

  /** What the sort reads besides the values. */
  readonly comment: string;
  readonly cpu: string;
  readonly gpu: string;

  /** Why it could not be read, if it could not. */
  readonly problem: string | null;
}

/**
 * What the service says about the chosen records.
 *
 * Provided by the comparison view, so its requests live exactly as long as the route: the record
 * library's selection is the same in every view that chooses several records, and a comparison
 * that went on reading while the report view changed that selection would be reading for nobody.
 *
 * Every record is asked for on its own, side by side; adding one to the comparison asks for that
 * one only (`KeyedRequests`). The numbers come from the record's own analysis endpoint, for the
 * metrics the comparison shows, so they are the service's - and 1.x's - to the last digit.
 */
@Injectable()
export class ComparisonData {
  private readonly library = inject(RecordLibraryStore);
  private readonly state = inject(ComparisonState);
  private readonly client = inject(ComparisonClient);
  private readonly editor = inject(RecordEditor);

  /** This view's own choice in the library: the list beside it is given the same scope. */
  private readonly choice = this.library.selection('comparison');

  /** The chosen records, in the order they were chosen. */
  readonly records = this.choice.records;

  private readonly catalogResource = httpResource<MetricInfoDto[]>(() => '/api/analysis/metrics');

  /**
   * The metrics a comparison can show: those computed from frame times. The GPU-busy ones are
   * left out, as 1.x leaves them out of its comparison: a capture without that column has no
   * value for them, and a bar of nothing reads as zero.
   */
  readonly catalog = computed(() =>
    (this.catalogResource.hasValue() ? this.catalogResource.value() : []).filter((metric) => metric.source === 'frametimes'),
  );

  private readonly details = new KeyedRequests<RecordDetailDto>(
    () => this.records().map((record) => detailAddress(record.id)),
    (address) => this.client.detail(address),
  );

  /** The chosen captures that do not know when the display showed their frames, as far as they are read. */
  readonly withoutDisplayTimes = computed(() => {
    const details = this.details.answers();

    return this.records().filter((record) => {
      const answer = details.get(detailAddress(record.id));

      return answer?.state === 'ready' && !(answer.value.runs.length > 0 && answer.value.runs.every((run) => run.hasDisplayChange));
    });
  });

  /**
   * What the comparison is of. Display changes only where every run of every capture has them, as in 1.x: a capture measured by its
   * presents beside one measured by the display would be a comparison of the two ways to measure.
   */
  readonly samples = computed<FrameSamples>(() =>
    this.state.samples() === 'displaychange' && this.withoutDisplayTimes().length === 0 ? 'displaychange' : 'presents',
  );

  private readonly analysisAddresses = computed(() => {
    const metrics = this.state.metrics();
    const range = this.state.range();
    const samples = this.samples();

    return new Map(this.records().map((record) => [record.id, analysisAddress(record.id, metrics, range, samples)]));
  });

  private readonly analyses = new KeyedRequests<AnalysisDetailsDto>(
    () => [...this.analysisAddresses().values()],
    (address) => this.client.analysis(address),
  );

  /**
   * The last numbers of each record, kept while new ones are on their way: another metric asks
   * every record again, and bars that dropped to nothing for the length of a request would blink.
   */
  private readonly lastAnalysis = signal<ReadonlyMap<string, AnalysisDetailsDto>>(new Map());

  /** Every chosen capture, in the order chosen, with its colour, its label and its numbers. */
  readonly entries = computed<readonly ComparisonEntry[]>(() => {
    const records = this.records();
    const choice = this.state.label();
    const custom = this.state.customLabels();
    const metrics = this.state.metrics();
    const details = this.details.answers();
    const analyses = this.analyses.answers();
    const addresses = this.analysisAddresses();
    const last = this.lastAnalysis();

    const readDetail = (id: string) => {
      const answer = details.get(detailAddress(id));

      return answer?.state === 'ready' ? answer.value : null;
    };

    const games = records.map((record) => readDetail(record.id)?.info.gameName || record.gameName || record.name);
    const severalGames = new Set(games).size > 1;
    const labelled = records.map((listed, order) => {
      const detail = readDetail(listed.id);
      const summary = detail?.summary ?? listed;

      return { label: labelOf(summary, detail, choice, custom.get(listed.id)), game: games[order], createdAt: summary.createdAt };
    });
    const names = distinctNames(labelled);

    return records.map((listed, order) => {
      const detail = readDetail(listed.id);
      const summary = detail?.summary ?? listed;
      const colorToken = `series-${(order % SERIES_COLORS) + 1}`;
      const answer = analyses.get(addresses.get(listed.id)!);
      const analysis = answer?.state === 'ready' ? answer.value : (last.get(listed.id) ?? null);
      const failed = details.get(detailAddress(listed.id));
      const byKey = new Map((analysis?.metrics ?? []).map((metric) => [metric.key.toLowerCase(), metric.value ?? null]));

      return {
        id: listed.id,
        order,
        colorToken,
        color: `var(--cx-${colorToken})`,
        summary,
        detail,
        label: labelled[order].label,
        name: names[order],
        game: games[order],
        meta: [severalGames ? games[order] : null, formatDate(summary.createdAt), formatFrames(summary.frameCount)]
          .filter((part) => !!part)
          .join(' · '),
        analysis,
        values: metrics.map((key) => {
          const value = byKey.get(key.toLowerCase());

          return value === undefined || value === null || !Number.isFinite(value) ? null : value;
        }),
        stutter: analysis?.framePacing.stutterPercent ?? null,
        loading: answer?.state === 'loading',
        comment: contextValue('comment', summary, detail),
        cpu: contextValue('cpu', summary, detail),
        gpu: contextValue('gpu', summary, detail),
        problem:
          failed?.state === 'failed' ? failed.reason : answer?.state === 'failed' && !analysis ? answer.reason : null,
      };
    });
  });

  /**
   * The captures a chart draws: the first eight chosen, one per series colour. More than eight
   * curves in one chart cannot be told apart; the table lists every capture.
   */
  readonly charted = computed(() => this.entries().slice(0, SERIES_COLORS));

  /**
   * Whether a chart of frames was shown. Their frames are read from then on, and kept while their
   * records are chosen: a hundred thousand frames per capture are not worth reading again for
   * every switch between tabs.
   */
  private readonly framesWanted = signal(false);

  private readonly frames = new KeyedRequests<AnalysisSeriesDto>(
    () => (this.framesWanted() ? this.charted().map((entry) => seriesAddress(entry.id, this.samples())) : []),
    (address) => this.client.series(address),
  );

  /** Typed arrays made once per answer, not once per change of label or colour. */
  private readonly typed = new WeakMap<AnalysisSeriesDto, { time: Float64Array; frametimes: Float64Array; fps: Float64Array }>();

  /** The frames of every charted capture that has arrived, in the order chosen. */
  readonly curves = computed<readonly CaptureCurve[]>(() => {
    const answers = this.frames.answers();
    const samples = this.samples();

    return this.charted().flatMap((entry) => {
      const answer = answers.get(seriesAddress(entry.id, samples));

      return answer?.state === 'ready' ? [{ entry, ...this.arrays(answer.value) }] : [];
    });
  });

  /** Whether frames of a charted capture are still on their way. */
  readonly curvesLoading = computed(() => {
    const answers = this.frames.answers();

    return this.charted().some((entry) => answers.get(seriesAddress(entry.id, this.samples()))?.state === 'loading');
  });

  /** The captures in the order of the bars and the table. */
  readonly sorted = computed(() => sortEntries(this.entries(), this.state.sort()));

  /** The capture the others are measured against: the one chosen as such, else the first chosen. */
  readonly baseline = computed<ComparisonEntry | null>(() => {
    const entries = this.entries();
    const chosen = this.state.baseline();

    return entries.find((entry) => entry.id === chosen) ?? entries[0] ?? null;
  });

  /** The one game every chosen capture is of, or nothing where they are of several. */
  readonly game = computed(() => {
    const games = new Set(this.entries().map((entry) => entry.game));

    return games.size === 1 ? [...games][0] : null;
  });

  /** The processors and graphics cards the captures were taken on, each named once. */
  readonly hardware = computed(() => {
    const entries = this.entries();
    const distinct = (values: string[]) => [...new Set(values.filter((value) => value !== ''))];

    return { cpus: distinct(entries.map((entry) => entry.cpu)), gpus: distinct(entries.map((entry) => entry.gpu)) };
  });

  /** The catalogue's entry for each of the comparison's metrics, in their order. */
  readonly metrics = computed(() => {
    const catalog = this.catalog();

    return this.state.metrics().map(
      (key) =>
        catalog.find((metric) => metric.key.toLowerCase() === key.toLowerCase()) ?? {
          key,
          label: key,
          name: key,
          description: key,
          source: 'frametimes',
        },
    );
  });

  constructor() {
    // A record edited from anywhere - the list's menu, F2 - is read again: its label may come from
    // what was edited.
    effect(() => {
      const change = this.editor.lastChange();

      if (change?.kind === 'saved') {
        untracked(() => this.details.reload((address) => address === detailAddress(change.id)));
      }
    });

    effect(() => {
      const answers = this.analyses.answers();
      const addresses = this.analysisAddresses();

      untracked(() => {
        const last = new Map<string, AnalysisDetailsDto>();

        for (const [id, address] of addresses) {
          const answer = answers.get(address);
          const kept = this.lastAnalysis().get(id);

          if (answer?.state === 'ready') {
            last.set(id, answer.value);
          } else if (kept) {
            last.set(id, kept);
          }
        }

        this.lastAnalysis.set(last);
      });
    });
  }

  /**
   * The stretch of the captures on screen in the chart over time; `null` shows all of them. A
   * view, not a range: zooming changes what is drawn, "Set as range" what is computed.
   */
  readonly view = signal<ChartWindow | null>(null);

  /** Whether the view on screen is something else than the range every number is cut to. */
  readonly viewIsNewRange = computed(() => {
    const view = this.view();
    const range = this.state.range();

    return view !== null && (range === null || round(view.start) !== round(range.start) || round(view.end) !== round(range.end));
  });

  /** Cuts every capture to the seconds on screen. */
  setRangeFromView(): void {
    const view = this.view();

    if (view) {
      this.state.range.set({ start: round(view.start), end: round(view.end) });
    }
  }

  /** Computes every number over all of each capture again. */
  resetRange(): void {
    this.state.range.set(null);
  }

  /** Reads the frames of the charted captures, from now on. */
  wantFrames(): void {
    this.framesWanted.set(true);
  }

  /** Takes one capture out of the comparison. */
  remove(id: string): void {
    if (this.choice.ids().includes(id)) {
      this.choice.toggle(id);
    }
  }

  /** Takes every capture out. */
  clear(): void {
    this.choice.clear();
  }

  private arrays(series: AnalysisSeriesDto): { time: Float64Array; frametimes: Float64Array; fps: Float64Array } {
    let arrays = this.typed.get(series);

    if (!arrays) {
      // A frame the display never showed has no display change, and no point in the curve.
      const shown = series.displayChange;
      const at = shown ? shown.flatMap((value, index) => (value === null ? [] : [index])) : null;
      const time = Float64Array.from(at ? at.map((index) => series.time[index]) : series.time);
      const frametimes = Float64Array.from(at ? at.map((index) => shown![index]!) : (series.frametimes ?? []));
      const fps = new Float64Array(frametimes.length);

      // 1000 over each frame time, as the service's own frame rate curve is computed.
      for (let at = 0; at < frametimes.length; at++) {
        fps[at] = 1000 / frametimes[at];
      }

      arrays = { time, frametimes, fps };
      this.typed.set(series, arrays);
    }

    return arrays;
  }
}
