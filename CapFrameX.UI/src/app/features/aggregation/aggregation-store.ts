import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Observable, catchError, concat, debounceTime, firstValueFrom, map, of, switchMap } from 'rxjs';

import { describeError } from '../../core/http/problem-details';
import { AggregationClient } from '../../data-access/aggregation-client';
import {
  AggregationOptions,
  AggregationPreviewDto,
  AggregationRequest,
  AggregationResultDto,
} from '../../data-access/aggregation-contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { chosenResult } from './aggregation-model';

/** What the options read before the service said what its settings hold: CapFrameX 1.x's defaults. */
export const DEFAULT_OPTIONS: AggregationOptions = {
  secondMetric: 'p1',
  thirdMetric: 'p0dot2',
  relatedMetric: 'second',
  outlierPercentage: 3,
};

/**
 * How long the choice has to rest before the service is asked: a Shift+click that chooses ten
 * records is one question, not ten.
 */
const SETTLE_MS = 60;

/** What the last save did, for the card that says so. */
export interface SavedNotice {
  readonly at: Date;

  /** The record to open; null while the index has not taken it up. */
  readonly recordId: string | null;

  /** The file in the capture folder, where the database did not take the record; else null. */
  readonly fileName: string | null;

  /** Why it did not. */
  readonly problem?: string | null;

  /** What happened, in a sentence. */
  readonly message: string;
  readonly result: AggregationResultDto | null;
}

type PreviewState =
  | { readonly kind: 'none' }
  | { readonly kind: 'loading' }
  | { readonly kind: 'ok'; readonly preview: AggregationPreviewDto }
  | { readonly kind: 'failed'; readonly message: string };

/**
 * The aggregation as the view sees it: the chosen captures as runs, their outliers, the result,
 * the options and saving.
 *
 * The captures are the record library's choice of several, in the order they were chosen; the
 * first one decides the game. Every change of the choice or of an option asks the service for a
 * new preview, which changes nothing; the numbers on screen stay, fainter, until it answers.
 *
 * Provided by the view, so it lives as long as the view is open and lets go when it closes.
 */
@Injectable()
export class AggregationStore {
  private readonly library = inject(RecordLibraryStore);
  private readonly client = inject(AggregationClient);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  /** What the user set here; what is not set here is the settings', which the preview reports. */
  private readonly chosenOptions = signal<Partial<AggregationOptions>>({});

  /** This view's own choice in the library: the list beside it is given the same scope. */
  private readonly choice = this.library.selection('aggregation');

  /** The chosen records, in the order chosen. */
  readonly ids = this.choice.ids;

  /** The last preview the service gave. */
  readonly preview = signal<AggregationPreviewDto | null>(null);

  /** Whether a newer preview is on its way. */
  readonly loading = signal(false);

  /** Why the service could not give one. */
  readonly error = signal<string | null>(null);

  /** Whether the result shown and saved keeps the outliers; 1.x offers both. */
  readonly includeOutliers = signal(false);

  readonly saving = signal(false);
  readonly saved = signal<SavedNotice | null>(null);
  readonly saveError = signal<string | null>(null);

  /** The options in effect: what was set here over what the settings hold. */
  readonly options = computed<AggregationOptions>(() => ({
    ...(this.preview()?.options ?? DEFAULT_OPTIONS),
    ...this.chosenOptions(),
  }));

  /** The result shown, and the one saving writes. */
  readonly result = computed(() => {
    const preview = this.preview();

    return preview ? chosenResult(preview, this.includeOutliers()) : null;
  });

  /** Whether "Save as new record" can be pressed, and if not, why. */
  readonly saveBlocked = computed<string | null>(() => {
    const preview = this.preview();

    if (this.ids().length === 0) {
      return 'Choose the captures to aggregate first.';
    }

    if (!preview || this.loading()) {
      return 'Waiting for the service.';
    }

    return preview.canAggregate ? null : (preview.reason ?? 'These captures cannot be aggregated.');
  });

  private readonly request = computed<AggregationRequest | null>(() => {
    const ids = this.ids();

    return ids.length === 0 ? null : { recordIds: ids, ...this.chosenOptions() };
  });

  constructor() {
    toObservable(this.request)
      .pipe(
        debounceTime(SETTLE_MS),
        switchMap((request) => (request === null ? of<PreviewState>({ kind: 'none' }) : this.ask(request))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => this.apply(state));
  }

  /** Sets an option, asks again, and keeps it in the service's settings as 1.x keeps it. */
  setOption(patch: Partial<AggregationOptions>): void {
    this.chosenOptions.update((options) => ({ ...options, ...patch }));
    this.client.remember(patch).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ error: () => undefined });
  }

  /** Takes a capture out of the aggregation: out of the library's choice, as 1.x's Delete key does. */
  remove(id: string): void {
    if (this.ids().includes(id)) {
      this.choice.toggle(id);
    }
  }

  /** Empties the choice. */
  clear(): void {
    this.choice.clear();
  }

  /** Saves the aggregate as a new record. */
  async save(): Promise<void> {
    if (this.saving() || this.saveBlocked() !== null) {
      return;
    }

    const includeOutliers = this.includeOutliers();

    this.saving.set(true);
    this.saveError.set(null);

    try {
      const saved = await firstValueFrom(
        this.client.save({ recordIds: this.ids(), ...this.chosenOptions(), includeOutliers }),
      );
      const runs = saved.result.runs;

      this.saved.set({
        at: new Date(),
        recordId: saved.record?.id ?? null,
        fileName: saved.fileName ?? null,
        problem: saved.problem ?? null,
        message: `${runs} runs aggregated${saved.includesOutliers ? ', outliers included' : ''}`,
        result: saved.result,
      });
    } catch (failure) {
      const already = alreadySaved(failure);

      if (already) {
        this.saved.set({ at: new Date(), recordId: already.recordId, fileName: null, message: already.message, result: null });
      } else {
        const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;

        this.saveError.set(described ? (described.detail ?? described.title) : 'The record could not be saved.');
      }
    } finally {
      this.saving.set(false);
    }
  }

  /** Opens a record in the analysis view. */
  async openInAnalysis(id: string): Promise<void> {
    this.library.select(id);
    await this.router.navigateByUrl('/analysis');
  }

  private ask(request: AggregationRequest): Observable<PreviewState> {
    return concat(
      of<PreviewState>({ kind: 'loading' }),
      this.client.preview(request).pipe(
        map((preview): PreviewState => ({ kind: 'ok', preview })),
        catchError((failure: unknown) => {
          const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;

          return of<PreviewState>({
            kind: 'failed',
            message: described ? [described.title, described.detail].filter(Boolean).join(' ') : 'The service gave no answer.',
          });
        }),
      ),
    );
  }

  private apply(state: PreviewState): void {
    switch (state.kind) {
      case 'none':
        this.preview.set(null);
        this.loading.set(false);
        this.error.set(null);
        break;
      case 'loading':
        this.loading.set(true);
        break;
      case 'ok':
        this.preview.set(state.preview);
        this.loading.set(false);
        this.error.set(null);
        break;
      case 'failed':
        // Numbers for a choice the service could not answer would be numbers for another choice.
        this.preview.set(null);
        this.loading.set(false);
        this.error.set(state.message);
        break;
    }
  }
}

/** The service's answer to runs saved before: its sentence and the record that holds them. */
function alreadySaved(failure: unknown): { message: string; recordId: string | null } | null {
  if (!(failure instanceof HttpErrorResponse) || failure.status !== 409) {
    return null;
  }

  const body = failure.error as { recordId?: unknown; detail?: unknown } | null;

  if (!body || typeof body.recordId !== 'string') {
    return null;
  }

  return {
    message: typeof body.detail === 'string' ? body.detail : 'These runs are saved already.',
    recordId: body.recordId,
  };
}
