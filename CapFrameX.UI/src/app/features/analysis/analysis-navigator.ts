import { Injectable, effect, inject, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';

import { RecordLibraryStore } from '../../library/record-library-store';
import {
  AnalysisLocation,
  AnalysisRange,
  NO_LOCATION,
  locationParams,
  readLocation,
  roundSeconds,
  sameLocation,
} from './analysis-location';
import { AnalysisStore } from './analysis-store';

/**
 * Keeps the address bar and the analysis in step.
 *
 * The URL names the run and the range, and the record they belong to; the store asks the service
 * for exactly that. Every choice the user makes - another run, a range set or reset - goes through
 * the URL, so a reload or a link opens the same numbers, and the back button returns to the ones
 * before.
 *
 * A record opened whole leaves the URL alone (`/analysis`): which record is open is the list's
 * selection, and a parameter that only repeats it would turn every click in the list into a
 * history entry. The record is written when there is something about it to keep.
 *
 * Provided by the analysis view, so it lives exactly as long as the route: while another view is
 * open nothing here listens.
 */
@Injectable()
export class AnalysisNavigator {
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly store = inject(AnalysisStore);
  private readonly library = inject(RecordLibraryStore);

  private readonly query = toSignal(this.route.queryParams, { initialValue: {} });

  constructor() {
    let entering = true;
    let linkedRecord: string | null = null;

    effect(() => {
      const url = readLocation(this.query());
      const selected = this.library.selectedId();

      untracked(() => {
        const previous = this.store.location();
        const entered = entering;

        entering = false;

        if (url.record === null) {
          // Back from another view, through the rail, which knows nothing of runs and ranges:
          // what was open stays open, and the URL is made to say so again.
          if (entered && selected !== null && previous.record === selected && hasChoice(previous)) {
            this.go(previous, true);

            return;
          }

          const whole = { ...NO_LOCATION, record: selected };

          if (!sameLocation(whole, previous)) {
            this.store.location.set(whole);
          }

          return;
        }

        if (!sameLocation(url, previous)) {
          this.store.location.set(url);
        }

        // A link, a reload, or the back button names a record: the list follows.
        if (url.record !== linkedRecord) {
          linkedRecord = url.record;

          if (url.record !== selected) {
            this.library.select(url.record);
          }

          return;
        }

        // Another record was clicked in the list: it opens whole, in every run.
        if (selected !== null && selected !== url.record) {
          this.go({ ...NO_LOCATION, record: selected }, false);
        }
      });
    });
  }

  /** Analyses one run, or every run together; the range does not carry over to another run. */
  selectRun(run: number | null): void {
    this.go({ ...this.current(), run, range: null }, false);
  }

  /** Makes a stretch of the run the analysis range. */
  setRange(range: AnalysisRange): void {
    this.go({ ...this.current(), range: { start: roundSeconds(range.start), end: roundSeconds(range.end) } }, false);
  }

  /** Analyses the whole run again. */
  resetRange(): void {
    this.go({ ...this.current(), range: null }, false);
  }

  private current(): AnalysisLocation {
    const location = this.store.location();
    const selected = this.library.selectedId();

    return location.record === selected ? location : { ...NO_LOCATION, record: selected };
  }

  private go(location: AnalysisLocation, replaceUrl: boolean): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: locationParams(hasChoice(location) ? location : NO_LOCATION),
      queryParamsHandling: 'merge',
      replaceUrl,
    });
  }
}

/** Whether a location says more than "this record, whole". */
function hasChoice(location: AnalysisLocation): boolean {
  return location.run !== null || location.range !== null;
}
