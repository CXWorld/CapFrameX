/**
 * What the service sends and accepts about sensors, kept in step with
 * `CapFrameX.Service.Contracts/Telemetry` by hand, like `contracts.ts`.
 */

/** The kinds of hardware, in the order the service lists them. */
export type SensorHardwareKind =
  | 'cpu'
  | 'gpu'
  | 'memory'
  | 'storage'
  | 'motherboard'
  | 'network'
  | 'battery'
  | 'psu'
  | 'other';

/** Whether something works on this machine, and if not, why. */
export interface SensorAccessDto {
  state: 'available' | 'unavailable' | 'planned' | string;
  reason?: string | null;
}

export interface SensorDto {
  id: string;
  name: string;
  /** What it measures, in lower case: temperature, power, load, ... */
  type: string;
  unit: string;
  /** The well-known metric it serves, such as `gpu.temp`. */
  metricKey: string | null;
  logged: boolean;
  loggedByDefault: boolean;
  /** For a per-core or per-thread CPU reading: P, E, LPE, D, LP, or empty where all cores are alike. */
  coreType?: string | null;
  core?: number | null;
  thread?: number | null;
}

export interface SensorDeviceDto {
  id: string;
  name: string;
  kind: SensorHardwareKind | string;
  sensors: SensorDto[];
}

export interface SensorsResponse {
  telemetry: SensorAccessDto;
  lowLevel: SensorAccessDto;
  /** What reads the sensors, for the footer. */
  source: string | null;
  pollingIntervalMs: number;
  devices: SensorDeviceDto[];
}

/** The polling intervals the interface offers, in milliseconds; the service accepts any in its range. */
export const POLLING_INTERVALS = [100, 250, 500, 1000, 2000] as const;

/** "250 ms", "1 s". */
export function pollingIntervalLabel(milliseconds: number): string {
  return milliseconds < 1000 ? `${milliseconds} ms` : `${milliseconds / 1000} s`;
}

/** The sensor section of the settings. */
export interface SensorSettingsDto {
  pollingIntervalMs: number;

  /**
   * Sensors whose logging the user switched away from the default, by sensor id: `true` logs one
   * that is off by default, `false` leaves out one that is on.
   */
  logged: Record<string, boolean>;
}

export interface SensorSettingsPatch {
  pollingIntervalMs?: number;
  logged?: Record<string, boolean>;
  resetLogged?: boolean;
}

export interface SensorLeaseRequest {
  sensorIds?: string[] | null;
  windowSeconds?: number;
}

export interface SensorLeaseDto {
  id: string;
  expiresInMs: number;
  windowSeconds: number;
  sensorCount: number;
}

export interface SensorValueDto {
  id: string;
  value: number | null;
}

export interface SensorStatisticsDto {
  id: string;
  minimum: number | null;
  average: number | null;
  maximum: number | null;
}

export interface SensorWindowDto {
  seconds: number;
  statistics: SensorStatisticsDto[];
}

/** The payload of `sensors.snapshot`. */
export interface SensorSnapshotDto {
  timestamp: string;
  intervalMs: number;
  values: SensorValueDto[];
  windows: SensorWindowDto[];
}

export interface SensorSeriesDto {
  id: string;
  values: (number | null)[];
}

export interface SensorHistoryDto {
  /** Milliseconds since the Unix epoch. */
  times: number[];
  series: SensorSeriesDto[];
}

/** What one sensor read during a recorded capture. */
export interface RecordSensorStatisticsDto {
  id: string;
  name: string;
  type: string;
  unit: string;
  minimum: number | null;
  average: number | null;
  maximum: number | null;
  samples: number;
}

export interface RecordSensorDeviceDto {
  id: string;
  name: string;
  kind: SensorHardwareKind | string;
  sensors: RecordSensorStatisticsDto[];
}

/** `GET /api/records/{id}/sensors`. */
export interface RecordSensorsResponse {
  recordId: string;
  runCount: number;
  devices: RecordSensorDeviceDto[];
}
