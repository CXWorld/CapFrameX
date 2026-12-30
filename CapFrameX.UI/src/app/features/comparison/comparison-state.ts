import { Injectable, signal } from '@angular/core';

import { ComparisonSetItemDto } from '../../data-access/comparison-contracts';
import { DEFAULT_LABEL, LabelChoice } from './comparison-labels';
import { ComparisonRange } from './comparison-requests';
import { ComparisonSort, DEFAULT_SORT } from './comparison-sort';

/** The views of a comparison, as its tabs name them in the URL. */
export type ComparisonTab = 'bars' | 'frametimes' | 'lshape' | 'variances' | 'distribution' | 'table';

export const COMPARISON_TABS: readonly { id: ComparisonTab; label: string }[] = [
  { id: 'bars', label: 'Bars' },
  { id: 'frametimes', label: 'Frame times' },
  { id: 'lshape', label: 'L-shape' },
  { id: 'variances', label: 'Variances' },
  { id: 'distribution', label: 'Distribution' },
  { id: 'table', label: 'Table' },
];

/** Whether a string names a tab, for what the URL says. */
export function isComparisonTab(value: string | null | undefined): value is ComparisonTab {
  return COMPARISON_TABS.some((tab) => tab.id === value);
}

/** What the curves over time show: the frame times, or their reciprocal. */
export type CurveKind = 'frametimes' | 'fps';

/** What the numbers and curves are made of: the times between two presents, or between two changes of the picture on the display. */
export type FrameSamples = 'presents' | 'displaychange';

/** The saved set the comparison on screen was opened from, or last saved as. */
export interface OpenSet {
  readonly id: string;
  readonly name: string;

  /** The revision it was read or saved at; a save sends it, so a newer one is not written over. */
  readonly revision: number;

  /** Its records the library no longer has. A save keeps them until the user takes them out. */
  readonly missing: readonly ComparisonSetItemDto[];

  /** What the comparison was when it was opened or saved, to tell whether it changed since. */
  readonly snapshot: string;
}

/** The metrics a comparison opens with: 1.x's first, second and third (`ComparisonViewModel`). */
export const DEFAULT_METRICS: readonly string[] = ['average', 'p1', 'p0dot2'];

/** How many metrics the bars show side by side, as in 1.x. */
export const MAXIMUM_METRICS = 3;

/**
 * How the comparison is set up, apart from which records are in it.
 *
 * Which records are compared is the record library's selection, in the order they were chosen
 * (`RecordLibraryStore.selection('comparison')`). Everything else a user arranges about a comparison - how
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

  /**
   * The seconds every capture is cut to, as 1.x's range slider cuts them, or nothing for all of
   * each. One range for all: a comparison is of the same benchmark scene, run several times.
   */
  readonly range = signal<ComparisonRange | null>(null);

  /**
   * Which frame times the comparison is of, as the user wants it. What it is of (`ComparisonData.samples`) can differ: where a
   * capture has no display times, presents count for all, since numbers of two kinds compare nothing.
   */
  readonly samples = signal<FrameSamples>('presents');

  /** What the chart over time shows. */
  readonly curve = signal<CurveKind>('frametimes');

  /** The tab last open, so the view opens on it again when it is entered without one in the URL. */
  readonly tab = signal<ComparisonTab>('bars');

  /** The saved set that is open, or nothing for a comparison that was never saved. */
  readonly openSet = signal<OpenSet | null>(null);

  /**
   * Whether the set that was open before the last restart has had its chance to open again. Once
   * per run of the application: a set the user let go of afterwards stays closed when the view is
   * left and entered again.
   */
  lastSetOffered = false;

  /**
   * The set the service was last told is open, by id; `null` for none, `undefined` while what it
   * holds is not known. So the service is told when that changes, not every time a set is touched.
   */
  rememberedSetId: string | null | undefined = undefined;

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
