import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';

import { rereader } from '../../core/reread';
import { AnalysisDetailsDto } from '../../data-access/analysis-contracts';
import { RecordDetailDto } from '../../data-access/contracts';
import { RecordEditor } from '../../library/record-editor';
import { RecordLibraryStore } from '../../library/record-library-store';
import { AnalysisLocation, AnalysisRange, NO_LOCATION } from './analysis-location';
import { analysisUrl } from './analysis-requests';
import { MetricStore } from './metric-store';

/**
 * The open record: what it is, and what the numbers say about it.
 *
 * Two resources rather than one request pipeline. Both are eager and both re-run when the
 * selection changes, so neither depends on an effect getting a tick - which is what left the
 * record list loading forever before. With nothing selected the request function returns
 * `undefined`, which is how a resource says "do not ask".
 *
 * Which run and which range are analysed is the address bar's: the view reads the URL into
 * `location` and this store asks the service for exactly that. A location written for another
 * record than the selected one counts for nothing, so a click on another capture never asks for a
 * run or a range of the one before it.
 */
@Injectable({ providedIn: 'root' })
export class AnalysisStore {
  private readonly library = inject(RecordLibraryStore);
  private readonly tiles = inject(MetricStore);
  private readonly editor = inject(RecordEditor);

  /** What the address bar names. Set by the view, which owns the route. */
  readonly location = signal<AnalysisLocation>(NO_LOCATION);

  /** The run being analysed, from zero, or `null` for every run together. */
  readonly run = computed<number | null>(() => this.ownLocation()?.run ?? null);

  /** The analysis range, or `null` for the whole run. */
  readonly range = computed<AnalysisRange | null>(() => this.ownLocation()?.range ?? null);

  private readonly ownLocation = computed(() => {
    const location = this.location();

    return location.record !== null && location.record === this.library.selectedId() ? location : null;
  });

  private readonly detailResource = httpResource<RecordDetailDto>(() => {
    const id = this.library.selectedId();

    return id === null ? undefined : `/api/records/${id}`;
  });

  // A string, so that a tick which changes nothing the service would see asks for nothing. The
  // tiles are named rather than left to the service's default, so that choosing another metric -
  // here or in another window - is a new request.
  private readonly analysisRequest = computed(() => {
    const id = this.library.selectedId();

    return id === null
      ? undefined
      : analysisUrl(id, { run: this.run(), range: this.range(), metrics: this.tiles.configured() });
  });

  private readonly analysisResource = httpResource<AnalysisDetailsDto>(() => this.analysisRequest());

  private readonly rereadDetail = rereader(this.detailResource);
  private readonly rereadAnalysis = rereader(this.analysisResource);

  /**
   * The last numbers of the open record, kept while the next ones are on their way.
   *
   * A new range or another run asks again, and a resource that is loading has no value: the tiles
   * would blink to dashes for the length of a request. Another record starts from nothing, so its
   * first paint never shows the numbers of the one before.
   */
  private readonly current = linkedSignal<
    { id: string | null; value: AnalysisDetailsDto | undefined },
    AnalysisDetailsDto | null
  >({
    source: () => ({
      id: this.library.selectedId(),
      value: this.analysisResource.hasValue() ? this.analysisResource.value() : undefined,
    }),
    computation: (source, previous) =>
      source.value ?? (previous && previous.source.id === source.id ? previous.value : null),
  });

  /** Whether an answer is still on its way. */
  readonly loading = computed(() => this.detailResource.isLoading() || this.analysisResource.isLoading());

  /** Whether new numbers are on their way while the old ones are still shown. */
  readonly refreshing = computed(() => this.analysisResource.isLoading() && this.current() !== null);

  /** What the capture recorded about itself. */
  readonly detail = computed(() => (this.detailResource.hasValue() ? this.detailResource.value() : null));

  /** The numbers. */
  readonly analysis = this.current.asReadonly();

  /** The runs of the open record, in the order they were recorded. */
  readonly runs = computed(() => this.detail()?.runs ?? []);

  /** Whether every analysed run carries GPU-busy times, which three metrics are computed from. */
  readonly hasGpuActive = computed(() => {
    const runs = this.runs();
    const run = this.run();
    const analysed = run === null ? runs : runs.filter((candidate) => candidate.index === run);

    return analysed.length > 0 && analysed.every((candidate) => candidate.hasGpuActive);
  });

  /** The pills above the chart. */
  readonly chips = computed(() => this.detail()?.chips ?? []);

  /** The tiles, in the order the user configured them. */
  readonly metrics = computed(() => this.analysis()?.metrics ?? []);

  /** How evenly the frames arrived. */
  readonly pacing = computed(() => this.analysis()?.framePacing ?? null);

  /** Latency, where the capture carries it. */
  readonly latency = computed(() => this.analysis()?.pcLatency ?? null);

  constructor() {
    // A record edited anywhere - from the list's menu, or through this view's "Edit info" - is read
    // again: its title and its chips come from the detail, and the list only replaces its own line.
    // The numbers stay: nothing "Edit info" changes is something they are computed from.
    effect(() => {
      const change = this.editor.lastChange();

      if (change?.kind === 'saved' && change.id === untracked(() => this.library.selectedId())) {
        this.rereadDetail();
      }
    });
  }

  /** Reads both again, after the record was edited. */
  refresh(): void {
    this.rereadDetail();
    this.rereadAnalysis();
  }
}
