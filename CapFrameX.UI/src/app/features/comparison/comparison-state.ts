import { Injectable, signal } from '@angular/core';

import { DEFAULT_LABEL, LabelChoice } from './comparison-labels';

/**
 * How the comparison is set up, apart from which records are in it.
 *
 * Which records are compared is the record library's selection, in the order they were chosen
 * (`RecordLibraryStore.selectedRecords`). Everything else a user arranges about a comparison - how
 * its captures are named - lives here, for the application's lifetime: going to another view and
 * back finds the comparison as it was left.
 *
 * Plain signals and no requests. What the service is asked is `ComparisonData`'s, which the view
 * provides, so nothing is read while the view is not open.
 */
@Injectable({ providedIn: 'root' })
export class ComparisonState {
  /** What each capture is called. */
  readonly label = signal<LabelChoice>(DEFAULT_LABEL);

  /** Names the user typed for single captures in this comparison, by record id. */
  readonly customLabels = signal<ReadonlyMap<string, string>>(new Map());

  /** Names one capture, or with an empty name gives it the label of the others again. */
  rename(id: string, name: string): void {
    const labels = new Map(this.customLabels());
    const typed = name.trim();

    if (typed) {
      labels.set(id, typed);
    } else {
      labels.delete(id);
    }

    this.customLabels.set(labels);
  }
}
