/** The power measurement device as the service reports it, kept in step with `CapFrameX.Service.Contracts/Power` by hand. */

export type PowerState = 'off' | 'starting' | 'measuring' | 'failed';

/** A device the service can speak to; whether one is connected shows when it is started. */
export interface PowerMeterDto {
  readonly id: string;
  readonly name: string;
  readonly available: boolean;
  readonly reason?: string | null;

  /** Whether it is at a serial port, which has to be chosen. */
  readonly needsPort: boolean;
  readonly ports: readonly string[];

  /** The times in milliseconds a reading can stand for. */
  readonly sampleMs: readonly number[];
  readonly defaultSampleMs: number;
}

export interface PowerStatusDto {
  readonly state: PowerState;

  /** Why nothing is measured, where that was not wanted. */
  readonly problem?: string | null;

  /** The device that measures, or did last. */
  readonly meter?: string | null;
  readonly port?: string | null;
  readonly sampleMs?: number | null;

  /** Packets a second, where the device counts them. */
  readonly deviceRate?: number | null;
  readonly lost?: number | null;
  readonly meters: readonly PowerMeterDto[];
}

export interface PowerStatisticsDto {
  readonly now?: number | null;
  readonly minimum?: number | null;
  readonly average?: number | null;
  readonly maximum?: number | null;
}

/** One line of the power supply. */
export interface PowerRailDto {
  readonly name: string;
  readonly volts?: number | null;
  readonly amperes?: number | null;
  readonly watts: number;
}

export interface PowerReadingsDto {
  readonly state: PowerState;

  /** Milliseconds since the Unix epoch, one per value of the three curves. */
  readonly times: readonly number[];
  readonly gpu: readonly number[];
  readonly cpu: readonly number[];
  readonly system: readonly number[];
  readonly gpuStatistics: PowerStatisticsDto;
  readonly cpuStatistics: PowerStatisticsDto;
  readonly systemStatistics: PowerStatisticsDto;
  readonly rails: readonly PowerRailDto[];
  readonly deviceRate?: number | null;
  readonly lost?: number | null;
}

/** What the user has set; `sampleMs` is null for what the device does by itself. */
export interface PowerSettingsDto {
  readonly meter?: string | null;
  readonly port?: string | null;
  readonly sampleMs?: number | null;

  /** Whether captures take in what is measured. */
  readonly logWithCaptures: boolean;

  /** Whether the measurement begins with the service. */
  readonly automatic: boolean;
}

/** One power over the time of a capture. */
export interface PowerCurveDto {
  readonly key: 'gpu' | 'cpu' | 'system';

  /** Whether a power measurement device says it; else the sensor of the part itself. */
  readonly measured: boolean;

  /** Seconds from the start of the capture. */
  readonly times: readonly number[];
  readonly watts: readonly number[];
}

export interface RecordPowerResponse {
  readonly recordId: string;
  readonly curves: readonly PowerCurveDto[];
}
