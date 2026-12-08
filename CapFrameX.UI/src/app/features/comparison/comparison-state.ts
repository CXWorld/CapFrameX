import { Injectable, signal } from '@angular/core';

import { DEFAULT_LABEL, LabelChoice } from './comparison-labels';
import { ComparisonSort, DEFAULT_SORT } from './comparison-sort';

/** The metrics a comparison opens with: 1.x's first, second and third (`ComparisonViewModel`). */
export const DEFAULT_METRICS: readonly string[] = ['average', 'p1', 'p0dot2'];

/** How many metrics the bars show side by side, as in 1.x. */
export const MAXIMUM_METRICS = 3;

/**
 * How the comparison is set up, apart from which records are in it.
 *
 * Which records are compared is the record library's selection, in the order they were chosen
 * (`RecordLibraryStore.selectedRecords`). Everything else a user arranges about a comparison - how
 * its captures are named, which metrics the bars show, how they are ordered, which capture the
 * others are measured against - lives here, for the application's lifetime: going to another view
 * and back finds the comparison as it was left.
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

  /** The metrics of the bars, first to third, as the service's keys. Never empty. */
  readonly metrics = signal<readonly string[]>(DEFAULT_METRICS);

  /** The order of the bars and the table. */
  readonly sort = signal<ComparisonSort>(DEFAULT_SORT);

  /** The capture the others are measured against, by record id; the first chosen while unset. */
  readonly baseline = signal<string | null>(null);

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

  /** Adds a metric after the others, up to three. */
  addMetric(key: string): void {
    this.metrics.update((metrics) =>
      metrics.includes(key) || metrics.length >= MAXIMUM_METRICS ? metrics : [...metrics, key],
    );
  }

  /** Takes a metric out; the last one stays, since bars of nothing compare nothing. */
  removeMetric(key: string): void {
    this.metrics.update((metrics) => (metrics.length > 1 ? metrics.filter((metric) => metric !== key) : metrics));

    // An order by a metric that is gone orders by the first one.
    const sorted = /^metric-(\d)$/.exec(this.sort().key);

    if (sorted && Number(sorted[1]) > this.metrics().length) {
      this.sort.update((sort) => ({ ...sort, key: 'metric-1' }));
    }
  }
}
