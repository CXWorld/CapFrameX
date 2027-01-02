/**
 * What the service sends and accepts.
 *
 * Hand-written for now and kept in step with `CapFrameX.Service.Contracts` by hand. WP-B4 replaces
 * this file with types generated from the service's OpenAPI document and adds a check that fails
 * the build when the two drift; until then, a change on the service side has to be made here too.
 */

export interface ServiceHealthDto {
  status: string;
  service: string;
  timestamp: string;
}

export interface AppVersionDto {
  applicationName: string;
  version: string;
  informationalVersion: string;
  targetFramework: string;
  processArchitecture: string;
  platform: string;
}

export type CapabilityState = 'available' | 'unavailable' | 'planned' | string;

export interface CapabilityDto {
  id: string;
  name: string;
  state: CapabilityState;
  scope: string;
  reason?: string | null;
}

export interface CapabilitiesResponse {
  platform: string;
  osDescription: string;
  processArchitecture: string;
  capabilities: CapabilityDto[];
}

export interface CaptureStatusDto {
  state: string;
  provider?: string | null;
  providerAvailable: boolean;
  startedAt?: string | null;
  activeProcessName?: string | null;
  unavailableReason?: string | null;
}

/* Records */

export interface RecordSummaryDto {
  id: string;
  name: string;
  gameName?: string | null;
  processName?: string | null;
  createdAt: string;
  durationSeconds: number;
  runCount: number;
  frameCount: number;
  sparkline: number[];
  processor?: string | null;
  gpu?: string | null;
  hasPcLatency: boolean;
  hasDisplayChange: boolean;
  averageFps?: number | null;
  p1Fps?: number | null;
  p99Fps?: number | null;
  comment?: string | null;

  /** Whether the capture is in the database. One that is not is a file in the capture folder. */
  inDatabase?: boolean;
}

export interface RecordsListResponse {
  records: RecordSummaryDto[];
  total: number;
}

export interface ChipDto {
  key: string;
  label: string;
}

export interface RecordInfoDto {
  gameName?: string | null;
  processName?: string | null;
  comment?: string | null;
  processor?: string | null;
  motherboard?: string | null;
  systemRam?: string | null;
  gpu?: string | null;
  gpuCount?: string | null;
  gpuCoreClock?: string | null;
  gpuMemoryClock?: string | null;
  baseDriverVersion?: string | null;
  driverPackage?: string | null;
  gpuDriverVersion?: string | null;
  os?: string | null;
  apiInfo?: string | null;
  resizableBar?: boolean | null;
  winGameMode?: boolean | null;
  hags?: boolean | null;
  presentationMode?: string | null;
  resolutionInfo?: string | null;
  appVersion?: string | null;
  deviceName?: string | null;
}

export interface RecordRunDto {
  index: number;
  durationSeconds: number;
  frameCount: number;
  presentMonRuntime?: string | null;
  hasPcLatency: boolean;
  hasDisplayChange: boolean;
  hasGpuActive: boolean;
}

export interface RecordSourceDto {
  filePath?: string | null;
  fileSize?: number | null;
  modifiedUtc?: string | null;
  indexVersion: number;

  /** Whether the capture is in the database: then the file is only where it came from. */
  inDatabase?: boolean;
}

export interface RecordDetailDto {
  summary: RecordSummaryDto;
  info: RecordInfoDto;
  runs: RecordRunDto[];
  chips: ChipDto[];
  source: RecordSourceDto;
}

/** A field left out is left alone; an empty string clears it. */
export interface RecordEdit {
  gameName?: string;
  comment?: string;
  processor?: string;
  gpu?: string;
  systemRam?: string;
  motherboard?: string;
  resolutionInfo?: string;
}

/* Analysis */

export interface PointDto {
  x: number;
  y: number;
}

export interface MetricDto {
  key: string;
  label: string;
  value?: number | null;
  unit: string;
}

export interface SpikeDto {
  timeSeconds: number;
  milliseconds: number;
}

export interface FramePacingDto {
  smoothPercent: number;
  stutterPercent: number;
  lowFpsPercent: number;
  spikeCount: number;
  worstSpike?: SpikeDto | null;
}

export interface PcLatencyDto {
  averageMs: number;
  p99Ms: number;
}

export interface AnalysisWindowDto {
  startSeconds: number;
  endSeconds: number;
  frameCount: number;
  run?: number | null;
}

export interface AnalysisThresholdsDto {
  stutteringFactor: number;
  stutteringThreshold: number;
  outlierMethod: string;
}

export interface AnalysisDto {
  metrics: MetricDto[];
  framePacing: FramePacingDto;
  pcLatency?: PcLatencyDto | null;
  lShape: PointDto[];
  distribution: PointDto[];
  window: AnalysisWindowDto;
  thresholds: AnalysisThresholdsDto;
}

/** Columnar: one time axis, every other column indexed by it, null where a frame has no value. */
export interface SeriesResponse {
  time: number[];
  frametimes?: number[] | null;
  fps?: number[] | null;
  displayChange?: (number | null)[] | null;
  pcLatency?: (number | null)[] | null;
  window: AnalysisWindowDto;
}

/* Settings and import */

export interface AnalysisSettingsDto {
  stutteringFactor: number;
  stutteringThreshold: number;
  movingAverageWindowSize: number;
  intervalAverageWindowTime: number;
  fpsValuesRoundingDigits: number;
  outlierMethod: string;
  metrics: string[];
  lShapeMetric: string;
}

export interface PathSettingsDto {
  captureDirectory: string;
}

export interface AppearanceSettingsDto {
  theme: string;

  /** Whether the interface follows the desktop it runs on, or looks the same everywhere. */
  adaptToDesktop: boolean;
}

export interface ImportSettingsDto {
  offered: boolean;
}

export interface AppSettingsDto {
  analysis: AnalysisSettingsDto;
  paths: PathSettingsDto;
  appearance: AppearanceSettingsDto;
  import: ImportSettingsDto;
  window?: import('./window-settings').WindowSettingsDto;
  report?: import('./report-contracts').ReportSettingsDto;

  /** How often sensors are read, and the user's changes to what captures log. */
  sensors?: import('./sensor-contracts').SensorSettingsDto;

  /** The power measurement device, and whether captures take in what it measures. */
  power?: import('./power').PowerSettingsDto;

  /** How saved captures are aggregated. */
  aggregation?: import('./aggregation-contracts').AggregationOptions;

  /** Size and place of the overlay. */
  overlay?: import('./overlay-contracts').OverlaySettingsDto;

  /** The capture settings; missing or null from a service that does not capture. */
  capture?: import('./capture-contracts').CaptureSettingsDto | null;

  /** What the service remembers about the comparison view: the saved set that was open last. */
  comparison?: import('./comparison-contracts').ComparisonSettingsDto | null;

  /** What the service remembers about the first start. Not there in a service from before the page for it. */
  welcome?: { answered: boolean } | null;

  /** Whether the service looks for updates, and for which. Not there in a service from before it did. */
  updates?: import('./updates').UpdateSettingsDto | null;

  /** The MCP server and its access token. Not there in a service from before it had one. */
  mcp?: import('./mcp').McpSettingsDto | null;
}

export interface AppSettingsPatch {
  analysis?: Partial<AnalysisSettingsDto>;
  paths?: { captureDirectory?: string };
  appearance?: { theme?: string; adaptToDesktop?: boolean };
  import?: { offered?: boolean };
  window?: import('./window-settings').WindowSettingsPatch;
  report?: import('./report-contracts').ReportSettingsPatch;
  sensors?: import('./sensor-contracts').SensorSettingsPatch;
  power?: Partial<import('./power').PowerSettingsDto>;
  aggregation?: Partial<import('./aggregation-contracts').AggregationOptions>;
  capture?: import('./capture-contracts').CaptureSettingsPatch;
  overlay?: import('./overlay-contracts').OverlaySettingsPatch;
  comparison?: import('./comparison-contracts').ComparisonSettingsPatch;
  welcome?: { answered?: boolean };
  updates?: Partial<import('./updates').UpdateSettingsDto>;
  mcp?: import('./mcp').McpSettingsPatch;
}

export interface ImportResultDto {
  imported: number;
  alreadyKnown: number;
  failed: number;
  total: number;
  errors: string[];
}
