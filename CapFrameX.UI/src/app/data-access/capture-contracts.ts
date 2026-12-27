/**
 * The capture's part of the service contract, as `/api/capture` and the event stream send it.
 *
 * A file of its own beside `contracts.ts`, so the capture can grow without touching what every other
 * view imports. The names and shapes follow `CapFrameX.Service.Contracts/Capture`.
 */

/** The states of the capture lifecycle. */
export type CaptureState = 'idle' | 'armed' | 'delay' | 'capturing' | 'processing';

/** The process a capture records, and why that one. */
export interface CaptureTargetDto {
  readonly processId: number;
  readonly processName: string;
  readonly pinned: boolean;
  /** `pinned`, or the rule of the automatic selection: `onlyCandidate`, `gpuDominant`, ... */
  readonly reason: string;
  readonly detail: string | null;
  readonly candidates: number;
}

/** Where the capture stands; times are as of `asOf`. */
export interface CaptureStatusDto {
  readonly state: CaptureState;
  readonly available: boolean;
  readonly unavailableReason: string | null;
  readonly source: string | null;
  readonly target: CaptureTargetDto | null;
  readonly captureTimeSeconds: number;
  readonly elapsedSeconds: number | null;
  readonly delayRemainingSeconds: number | null;
  readonly run: number | null;
  readonly runs: number;
  readonly asOf: string;
  readonly message: string | null;
}

/** One presenting process. */
export interface CaptureProcessDto {
  readonly processId: number;
  readonly name: string;
  readonly gameName: string | null;
  readonly graphicsApi: string | null;
  readonly presentMode: string | null;
  readonly framesPerSecond: number;
  readonly gpuBusyShare: number | null;
  readonly idleSeconds: number;
  readonly hasGeneratedFrames: boolean;
  readonly recentFrameTimes: readonly number[];
  readonly ignored: boolean;
  readonly isTarget: boolean;
}

/** The process list. */
export interface CaptureProcessesDto {
  readonly processes: readonly CaptureProcessDto[];
  readonly target: CaptureTargetDto | null;
  readonly ignoredNames: readonly string[];
  readonly watching: boolean;
}

/** One run of the history. */
export interface CaptureRunDto {
  readonly index: number;
  readonly capturedAt: string;
  readonly processName: string;
  readonly durationSeconds: number;
  readonly frameCount: number;
  readonly average: number;
  readonly second: number;
  readonly third: number;
  readonly deviationPercent: number | null;
  readonly outlier: boolean;
  readonly fileName: string | null;
}

/** Average, second and third metric over several runs. */
export interface CaptureResultDto {
  readonly average: number;
  readonly second: number;
  readonly third: number;
  readonly runs: number;
}

/** The run history. */
export interface CaptureHistoryDto {
  readonly enabled: boolean;
  readonly slots: number;
  readonly secondMetric: string;
  readonly thirdMetric: string;
  readonly relatedMetric: 'average' | 'second' | 'third';
  readonly outlierPercentage: number;
  readonly aggregate: boolean;
  readonly runs: readonly CaptureRunDto[];
  readonly resultSoFar: CaptureResultDto | null;
  readonly aggregated: CaptureResultDto | null;
  readonly aggregatedFileName: string | null;
}

/** The capture settings. */
export interface CaptureSettingsDto {
  readonly hotkey: string;
  readonly resetHistoryHotkey: string;
  readonly captureTimeSeconds: number;
  readonly startDelaySeconds: number;
  readonly hotkeySound: 'none' | 'sound' | 'voice';
  readonly hotkeySoundVolume: number;
  readonly hideOverlayWhileCapturing: boolean;
  readonly logSensors: boolean;
  readonly useRunHistory: boolean;
  readonly historyRuns: number;
  readonly secondMetric: string;
  readonly thirdMetric: string;
  readonly aggregate: boolean;
  readonly saveAggregationOnly: boolean;
  readonly outlierHandling: 'replace' | 'ignore';
  readonly outlierPercentage: number;
  readonly relatedMetric: 'average' | 'second' | 'third';

  /** Whether the list of programs that are no games is kept up to date. */
  readonly updateIgnoreList: boolean;

  /** Whether what the user puts on that list or takes off it is suggested to CapFrameX. */
  readonly suggestIgnored: boolean;
}

/** Changes to the capture settings; a field left out is left alone. */
export type CaptureSettingsPatch = Partial<CaptureSettingsDto>;

/** One line of the capture log. */
export interface CaptureLogEntryDto {
  readonly at: string;
  readonly text: string;
  readonly level: 'info' | 'warning' | 'error';
}

/** Short names of the metric keys the run history uses, as 1.x prints them. */
export const METRIC_SHORT_NAMES: Readonly<Record<string, string>> = {
  none: '–',
  max: 'Max',
  p99: 'P99',
  p95: 'P95',
  average: 'Avg',
  median: 'Med',
  p5: 'P5',
  p1: 'P1',
  p0dot2: 'P0.2',
  p0dot1: 'P0.1',
  onePercentLowAverage: '1% low',
  zerodotTwoPercentLowAverage: '0.2% low',
  zerodotOnePercentLowAverage: '0.1% low',
  onePercentLowIntegral: '1% low int',
  zerodotTwoPercentLowIntegral: '0.2% low int',
  zerodotOnePercentLowIntegral: '0.1% low int',
  min: 'Min',
  adaptiveStd: 'Adaptive STD',
};

/** The short name of a metric key. */
export function metricShortName(key: string): string {
  return METRIC_SHORT_NAMES[key] ?? key;
}

/** The live numbers of the target: what the banner and the compact window show while a game runs. */
export interface CaptureLiveMetrics {
  /** Frame rate over the last second. */
  readonly current: number | null;
  /** Average frame rate over the live window. */
  readonly average: number | null;
  /** 1% low average over the live window. */
  readonly onePercentLow: number | null;
  /** 1% percentile over the live window. */
  readonly p1?: number | null;
  /** Frame time over the last second, in milliseconds. */
  readonly frameTime: number | null;
  /** How long the live window is. */
  readonly windowSeconds?: number;
  /** How many frames it holds. */
  readonly windowFrames?: number;
}

/** One batch of the stream's `capture.live` topic. */
export interface CaptureLiveBatch {
  readonly processId: number;
  /** When each frame started, in seconds on the service's clock. */
  readonly times: readonly number[];
  /** Each frame's time, in milliseconds. */
  readonly frameTimes: readonly number[];
  readonly metrics: CaptureLiveMetrics;
  /** When the running capture started, on the same clock. */
  readonly captureStartSeconds: number | null;
  readonly state: CaptureState;
}
