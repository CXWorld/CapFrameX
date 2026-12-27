/**
 * What the analysis endpoints send beyond the shapes in `contracts.ts`.
 *
 * Kept apart from that file so the analysis can grow without every other view's branch touching
 * the same lines; WP-B4 replaces both with generated types. Each interface here extends the shared
 * one, so a value of it can be handed to anything that expects the shared shape.
 */

import { AnalysisDto, AnalysisThresholdsDto, FramePacingDto, MetricDto, SeriesResponse } from './contracts';

/** A metric with the frame time statistic that stands under it. */
export interface AnalysisMetricDto extends MetricDto {
  /** The same statistic over frame times, as 1.x lists it in milliseconds. */
  milliseconds?: number | null;

  /** What 1.x calls that frame time statistic ("P5", "1% High Average"). */
  millisecondsLabel?: string | null;

  /** What a tile calls it ("1% low"); `label` keeps 1.x's abbreviation ("1% Low Avg"). */
  name?: string | null;
}

/** A metric the service can compute, as a picker lists it. */
export interface MetricInfoDto {
  key: string;
  label: string;

  /** `frametimes`, or `gpuActive` for the metrics that need the GPU-busy column. */
  source: string;

  /** What a tile calls it. */
  name: string;

  /** What it is, spelled out ("1% low average"). */
  description: string;
}

export interface AnalysisThresholdsDetailsDto extends AnalysisThresholdsDto {
  /** The window of the moving average the adaptive standard deviation is measured against. */
  adaptiveStdWindowMs?: number;
}

export interface FramePacingDetailsDto extends FramePacingDto {
  /** The same split as the percentages, in seconds of the analysed stretch. */
  smoothSeconds?: number;
  stutterSeconds?: number;
  lowFpsSeconds?: number;
}

/** What the latency card shows beside the latency, where the capture has it. */
export interface FrameTimingsDto {
  /** Mean GPU-busy time. */
  gpuBusyMs?: number | null;

  /** Mean absolute animation error. */
  animationErrorMs?: number | null;
}

/** 1.x's estimate of the input lag, from present and display times. */
export interface InputLagDto {
  expectedMs: number;
  lowerBoundMs: number;
  upperBoundMs: number;
}

/** How many of the frames took a given amount longer or shorter than the one before: one of 1.x's five groups. */
export interface VarianceShareDto {
  /** The smallest difference in the group, in milliseconds. */
  fromMs: number;

  /** Where the next group begins; nothing for the last one, which has no end. */
  toMs?: number | null;

  /** Its share of all differences, in percent. */
  percent: number;
}

/** One analysis, with everything the analysis and the comparison draw. */
export interface AnalysisDetailsDto extends AnalysisDto {
  metrics: AnalysisMetricDto[];
  thresholds: AnalysisThresholdsDetailsDto;
  framePacing: FramePacingDetailsDto;

  /** The percentile bars, from P99 down to the 0.1% low, as the service orders them. */
  percentiles?: AnalysisMetricDto[] | null;
  timings?: FrameTimingsDto | null;
  inputLag?: InputLagDto | null;

  /** From the smallest differences to the largest; nothing where there are no two frames to compare. */
  variances?: VarianceShareDto[] | null;
}

/** The curves behind the chart, with the ones the analysis view adds. */
export interface AnalysisSeriesDto extends SeriesResponse {
  /** 1.x's moving average of the frame times, which the stutter threshold is a multiple of. */
  movingAverage?: number[] | null;

  /** 1.x's input lag estimate per displayed frame, and its bounds; null where a frame was dropped. */
  inputLag?: (number | null)[] | null;
  inputLagLowerBound?: (number | null)[] | null;
  inputLagUpperBound?: (number | null)[] | null;
}
