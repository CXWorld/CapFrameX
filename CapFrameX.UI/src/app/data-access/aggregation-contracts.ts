import { RecordSummaryDto } from './contracts';

/**
 * The aggregation of saved captures (`/api/aggregation`): the service's `Contracts/Aggregation`.
 *
 * Each chosen capture is a run; the service measures every run as CapFrameX 1.x's aggregation page
 * does, flags the outliers and computes the result over the runs that count.
 */

/** How saved captures are aggregated: the options of 1.x's aggregation page, kept by the service. */
export interface AggregationOptions {
  /** Key of the second metric, or `none`. */
  readonly secondMetric: string;

  /** Key of the third metric, or `none`. */
  readonly thirdMetric: string;

  /** Which of the three the outlier analysis compares: `average`, `second` or `third`. */
  readonly relatedMetric: RelatedMetric;

  /** How far from the median a run may lie before it is an outlier, in per cent (1 to 9). */
  readonly outlierPercentage: number;
}

export type RelatedMetric = 'average' | 'second' | 'third';

/** The outlier percentages 1.x offers. */
export const OUTLIER_PERCENTAGES: readonly number[] = [1, 2, 3, 4, 5, 6, 7, 8, 9];

/** Which captures, and how. An option left out is the one the settings hold. */
export interface AggregationRequest extends Partial<AggregationOptions> {
  readonly recordIds: readonly string[];

  /** Saving only: whether outliers are written into the new record as well. */
  readonly includeOutliers?: boolean;
}

/** What aggregating the chosen captures would give; nothing is written. */
export interface AggregationPreviewDto {
  /** The game of the runs that count: the first capture's. */
  readonly gameName?: string | null;
  readonly processName?: string | null;

  /** The options every number was computed with. */
  readonly options: AggregationOptions;

  /** Every chosen capture, in the order chosen. */
  readonly runs: readonly AggregationRunDto[];

  /** The median of the related metric over the runs that count; null below two. */
  readonly median?: number | null;
  readonly counted: number;
  readonly outliers: number;
  readonly canAggregate: boolean;

  /** Why the runs cannot be aggregated, in the service's words. */
  readonly reason?: string | null;

  /** Every run that counts, outliers included. */
  readonly result?: AggregationResultDto | null;

  /** Without the outliers, where 1.x offers the choice: some runs are outliers, not all. */
  readonly withoutOutliers?: AggregationResultDto | null;
}

/** One chosen capture as a run. */
export interface AggregationRunDto {
  readonly recordId: string;

  /** The record as the library lists it; null when it is not indexed. */
  readonly record?: RecordSummaryDto | null;
  readonly average?: number | null;
  readonly second?: number | null;
  readonly third?: number | null;

  /** How far its related metric lies from the median, in per cent with the sign. */
  readonly deviation?: number | null;
  readonly outlier: boolean;

  /** Why it does not count; null when it counts. */
  readonly leftOut?: string | null;
}

/** The metrics over the frames of several runs taken together. */
export interface AggregationResultDto {
  readonly average: number;
  readonly second?: number | null;
  readonly third?: number | null;
  readonly runs: number;
  readonly frames: number;
  readonly durationSeconds: number;
}

/** What saving did. */
export interface AggregationSavedDto {
  /** The new record as the library lists it; null where it is a file the index has not taken up yet. */
  readonly record?: RecordSummaryDto | null;
  readonly result: AggregationResultDto;
  readonly includesOutliers: boolean;

  /** The file in the capture folder it was written to, because the database did not take it. */
  readonly fileName?: string | null;

  /** Why it did not, in a sentence. */
  readonly problem?: string | null;
}
