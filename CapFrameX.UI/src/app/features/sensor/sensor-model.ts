import { SensorDeviceDto, SensorDto, SensorsResponse } from '../../data-access/sensor-contracts';

/** The statistics of one sensor over the chosen window. */
export interface SensorStatistics {
  readonly minimum: number | null;
  readonly average: number | null;
  readonly maximum: number | null;
}

/** One tile of the live row: a well-known metric, so it reads the same on every platform. */
export interface TileDefinition {
  readonly metric: string;
  readonly label: string;
  readonly icon: string;
  /** Which series colour its sparkline takes, as in the mockup: GPU blue, CPU green, memory violet. */
  readonly color: string;
}

/** The six tiles of the mockup, in its order. */
export const TILES: readonly TileDefinition[] = [
  { metric: 'gpu.temp', label: 'GPU temp', icon: 'temperature', color: 'var(--cx-series-1)' },
  { metric: 'gpu.power', label: 'GPU power', icon: 'bolt', color: 'var(--cx-series-1)' },
  { metric: 'gpu.load', label: 'GPU load', icon: 'gauge', color: 'var(--cx-series-1)' },
  { metric: 'cpu.temp', label: 'CPU temp', icon: 'temperature', color: 'var(--cx-series-3)' },
  { metric: 'cpu.power', label: 'CPU power', icon: 'bolt', color: 'var(--cx-series-3)' },
  { metric: 'gpu.vram.used', label: 'VRAM used', icon: 'server-2', color: 'var(--cx-series-4)' },
];

/** One line of a live chart. */
export interface ChartLineDefinition {
  readonly metric: string;
  readonly label: string;
  readonly color: string;
}

/** The temperature chart: the GPU's hot spot, the GPU, the CPU package. */
export const TEMPERATURE_LINES: readonly ChartLineDefinition[] = [
  { metric: 'gpu.temp.hotspot', label: 'GPU hot spot', color: '--cx-series-2' },
  { metric: 'gpu.temp', label: 'GPU', color: '--cx-series-1' },
  { metric: 'cpu.temp', label: 'CPU package', color: '--cx-series-3' },
];

/** The power chart: the graphics card and the CPU package. */
export const POWER_LINES: readonly ChartLineDefinition[] = [
  { metric: 'gpu.power', label: 'GPU board', color: '--cx-series-1' },
  { metric: 'cpu.power', label: 'CPU package', color: '--cx-series-3' },
];

/** Every well-known metric the live tab draws a series of. */
export const CHARTED_METRICS: readonly string[] = [
  ...new Set([...TILES, ...TEMPERATURE_LINES, ...POWER_LINES].map((item) => item.metric)),
];

/** The windows the statistics and the charts can cover, in seconds. */
export const WINDOWS = [
  { id: '30', label: '30 s', seconds: 30 },
  { id: '120', label: '2 min', seconds: 120 },
  { id: '600', label: '10 min', seconds: 600 },
] as const;

/** The polling intervals the menu offers: the settings page offers the same ones. */
export { POLLING_INTERVALS } from '../../data-access/sensor-contracts';

/** The first sensor that serves a well-known metric, in the catalogue's order - which puts the first GPU first. */
export function sensorFor(catalog: SensorsResponse | null, metric: string): SensorDto | null {
  for (const device of catalog?.devices ?? []) {
    const sensor = device.sensors.find((candidate) => candidate.metricKey === metric);

    if (sensor) {
      return sensor;
    }
  }

  return null;
}

/** The thread loads of one core type. */
export interface ThreadGroup {
  readonly label: string;
  readonly sensors: readonly SensorDto[];
}

/** The order core types are listed in, and what a group of them is called. */
const CORE_TYPES: readonly [string, string][] = [
  ['P', 'P cores'],
  ['E', 'E cores'],
  ['LPE', 'LP E cores'],
  ['D', 'Dense cores'],
  ['LP', 'Low-power cores'],
  ['', 'Cores'],
];

/**
 * The per-thread (or, without threads, per-core) loads of the processors, by core type.
 *
 * The service says where each reading sits; nothing here guesses a core type from a name.
 */
export function threadGroups(catalog: SensorsResponse | null): ThreadGroup[] {
  const loads = (catalog?.devices ?? [])
    .filter((device) => device.kind === 'cpu')
    .flatMap((device) => device.sensors)
    .filter((sensor) => sensor.type === 'load' && sensor.coreType !== null && sensor.coreType !== undefined);

  return CORE_TYPES.map(([type, label]) => ({
    label,
    sensors: loads
      .filter((sensor) => sensor.coreType === type)
      .sort((a, b) => (a.core ?? 0) - (b.core ?? 0) || (a.thread ?? 0) - (b.thread ?? 0)),
  })).filter((group) => group.sensors.length > 0);
}

/**
 * Decimal places per kind of reading - the ones CapFrameX 1.x rounds its sensor report to, so a
 * value reads the same in both applications.
 */
const DIGITS: Readonly<Record<string, number>> = {
  voltage: 3,
  current: 1,
  power: 1,
  clock: 0,
  temperature: 0,
  load: 0,
  frequency: 0,
  fan: 0,
  flow: 1,
  control: 0,
  level: 0,
  factor: 2,
  data: 2,
  smalldata: 0,
  throughput: 1,
  timespan: 3,
  timing: 1,
  energy: 1,
  noise: 1,
  conductivity: 1,
  humidity: 0,
  latency: 1,
  datarate: 0,
};

/** The decimal places a reading of that type is shown with. */
export function digitsFor(type: string): number {
  return DIGITS[type.toLowerCase()] ?? 1;
}

const formatters = new Map<number, Intl.NumberFormat>();

/** A reading as the table shows it: grouped thousands, the type's decimals, a dash for nothing. */
export function formatValue(value: number | null | undefined, type: string): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const digits = digitsFor(type);
  let format = formatters.get(digits);

  if (!format) {
    format = new Intl.NumberFormat('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits });
    formatters.set(digits, format);
  }

  return format.format(value);
}

/** Below this a tile shows a decimal, if the kind of reading has any: 2.4 W and 2.9 W are not the same. */
const TILE_DECIMAL_BELOW = 20;

/**
 * A reading in a tile. Whether it has a decimal is decided by the highest reading of the window and
 * not by the value itself: a number that has one at 9.9 and none at 10 jumps back and forth between
 * two widths. An amount of memory always has one. The table has the exact value.
 */
export function formatTile(value: number | null | undefined, type: string, highest: number | null = null): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }

  const digits = type.toLowerCase() === 'data' || Math.max(value, highest ?? value) < TILE_DECIMAL_BELOW ? Math.min(digitsFor(type), 1) : 0;

  // Adding zero turns the minus zero of a small negative reading into a zero.
  return (Number(value.toFixed(digits)) + 0).toFixed(digits);
}

/** How many of a device's sensors captures log. */
export function loggedCount(device: SensorDeviceDto): number {
  return device.sensors.filter((sensor) => sensor.logged).length;
}

/** One line of the CSV export. */
export interface CsvRow {
  readonly device: string;
  readonly sensor: SensorDto;
  readonly now: number | null;
  readonly statistics: SensorStatistics | null;
}

/**
 * The live table as CSV: one line per sensor, with its device, the latest value and the
 * statistics over the window. Plain numbers with a decimal point, whatever the locale, so a
 * spreadsheet or a script reads them the same everywhere.
 */
export function toCsv(rows: readonly CsvRow[], windowSeconds: number): string {
  const header = [
    'Device',
    'Sensor',
    'Type',
    'Unit',
    'Now',
    `Min (${windowSeconds} s)`,
    `Avg (${windowSeconds} s)`,
    `Max (${windowSeconds} s)`,
    'Logged',
    'Id',
  ];

  const lines = rows.map((row) =>
    [
      row.device,
      row.sensor.name,
      row.sensor.type,
      row.sensor.unit,
      plain(row.now),
      plain(row.statistics?.minimum),
      plain(row.statistics?.average),
      plain(row.statistics?.maximum),
      row.sensor.logged ? 'yes' : 'no',
      row.sensor.id,
    ]
      .map(quote)
      .join(','),
  );

  return [header.map(quote).join(','), ...lines].join('\r\n') + '\r\n';
}

function plain(value: number | null | undefined): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '' : String(Math.round(value * 1000) / 1000);
}

function quote(field: string): string {
  return /[",\r\n]/.test(field) ? `"${field.replace(/"/g, '""')}"` : field;
}
