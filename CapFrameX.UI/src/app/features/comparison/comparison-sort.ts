/**
 * How the captures of a comparison are ordered in the bars and the table.
 *
 * 1.x's choices (`SortMetricItemsSource`): by the first, second or third metric, or by the
 * comment, the processor or the graphics card as their labels read, highest or last first by
 * default, optionally grouped by game first. One more: the order the captures were chosen in, which
 * is the order a saved set keeps.
 */
export type ComparisonSortKey = 'metric-1' | 'metric-2' | 'metric-3' | 'comment' | 'cpu' | 'gpu' | 'chosen';

export interface ComparisonSort {
  readonly key: ComparisonSortKey;

  /** Highest value first, or for a label Z to A; 1.x's default. */
  readonly descending: boolean;

  /** Captures of one game together, the games A to Z, sorted within each. */
  readonly grouped: boolean;
}

export const DEFAULT_SORT: ComparisonSort = { key: 'metric-1', descending: true, grouped: false };

export const SORT_KEYS: readonly ComparisonSortKey[] = ['metric-1', 'metric-2', 'metric-3', 'comment', 'cpu', 'gpu', 'chosen'];

/** What the sort menu calls an order. */
export function sortName(key: ComparisonSortKey): string {
  switch (key) {
    case 'metric-1':
      return 'first metric';
    case 'metric-2':
      return 'second metric';
    case 'metric-3':
      return 'third metric';
    case 'comment':
      return 'comment';
    case 'cpu':
      return 'CPU';
    case 'gpu':
      return 'GPU';
    default:
      return 'order chosen';
  }
}

/** Whether a string names an order, for what a saved set brings back. */
export function isSortKey(value: string | null | undefined): value is ComparisonSortKey {
  return SORT_KEYS.includes(value as ComparisonSortKey);
}

/** What a capture is sorted by. */
export interface Sortable {
  readonly order: number;
  readonly game: string;

  /** The values of the comparison's metrics, in the order the metrics are chosen. */
  readonly values: readonly (number | null)[];
  readonly comment: string;
  readonly cpu: string;
  readonly gpu: string;
}

const NATURAL = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

/**
 * The captures in the order a sort asks for.
 *
 * A capture without the value sorted by goes last whichever the direction, as the record list does
 * with a capture that was never measured. Equal values keep the order chosen, so a sort never
 * shuffles what it cannot tell apart. Labels compare as 1.x's `AlphanumericComparer` does: "8P +
 * 16E" after "8P + 8E".
 */
export function sortEntries<T extends Sortable>(entries: readonly T[], sort: ComparisonSort): T[] {
  const direction = sort.descending ? -1 : 1;

  const compare = (a: T, b: T): number => {
    if (sort.grouped && a.game !== b.game) {
      return NATURAL.compare(a.game, b.game);
    }

    // The order chosen has no direction: it is the order the user put the captures in.
    if (sort.key === 'chosen') {
      return a.order - b.order;
    }

    const metric = /^metric-(\d)$/.exec(sort.key);
    let result: number;

    if (metric) {
      const at = Number(metric[1]) - 1;
      const x = a.values[at];
      const y = b.values[at];

      if (x === null || x === undefined || !Number.isFinite(x)) {
        return y === null || y === undefined || !Number.isFinite(y) ? a.order - b.order : 1;
      }

      if (y === null || y === undefined || !Number.isFinite(y)) {
        return -1;
      }

      result = direction * (x - y);
    } else {
      const field = sort.key as 'comment' | 'cpu' | 'gpu';
      const x = a[field];
      const y = b[field];

      if (!x || !y) {
        return !x && !y ? a.order - b.order : x ? -1 : 1;
      }

      result = direction * NATURAL.compare(x, y);
    }

    return result || a.order - b.order;
  };

  return [...entries].sort(compare);
}
