import { Frame, OverlayEditorTileDto } from '../../../data-access/overlay-editor-client';

/** What a kind of tile is called, and its icon. The kinds are those of CapFrameX 1.x's designer. */
const KINDS: Readonly<Record<string, readonly [name: string, icon: string]>> = {
  metric: ['Reading', 'activity'],
  text: ['Text', 'typography'],
  chart: ['Chart', 'chart-line'],
  bar: ['Bar', 'adjustments-horizontal'],
  gauge: ['Gauge', 'gauge'],
  group: ['Group of readings', 'table'],
  container: ['Container', 'box'],
  icon: ['Icon', 'bolt'],
  image: ['Picture', 'photo'],
  runHistory: ['Run history', 'history'],
  classicRows: ['Classic rows', 'list-details'],
};

/** What the readings every PC has are called. The others have a name with the source they come from. */
const READINGS: Readonly<Record<string, string>> = {
  fpsCurrent: 'Frame rate',
  fps: 'Average frame rate',
  fps1pctLow: '1 % low',
  fps0dot1pctLow: '0.1 % low',
  fps0dot2pctLow: '0.2 % low',
  fpsP1: 'P1',
  fpsP0dot1: 'P0.1',
  fpsP0dot2: 'P0.2',
  frametime: 'Frame time',
  frametimeCurrent: 'Frame time',
  frametimes: 'Frame times',
  displayTime: 'Display time',
  displaytimes: 'Display times',
  framerates: 'Frame rates',
  framespersecond: 'Counted frame rate',
  stuttering: 'Stutter',
  pcLatency: 'PC latency',
  animationError: 'Animation error',
  gpuActiveTime: 'GPU busy',
  gpuActiveDeviation: 'GPU busy deviation',
  cpuActiveTime: 'CPU busy',
  gpuName: 'GPU name',
  gpuNameShort: 'GPU name',
  cpuName: 'CPU name',
  cpuNameShort: 'CPU name',
  gpuLoad: 'GPU load',
  gpuTemp: 'GPU temperature',
  gpuHotSpot: 'GPU hot spot',
  gpuPower: 'GPU power',
  gpuClock: 'GPU clock',
  gpuMemoryClock: 'GPU memory clock',
  gpuFan: 'GPU fan',
  gpuFanPercent: 'GPU fan',
  gpuDriver: 'GPU driver',
  vramUsed: 'VRAM used',
  vramTotal: 'VRAM',
  vramTemp: 'VRAM temperature',
  vramTempSpread: 'VRAM spread',
  cpuLoad: 'CPU load',
  cpuTemp: 'CPU temperature',
  cpuPower: 'CPU power',
  cpuClock: 'CPU clock',
  cpuPCoreClock: 'P-core clock',
  cpuECoreClock: 'E-core clock',
  ramUsed: 'RAM used',
  processName: 'Game',
  graphicsApi: 'Graphics API',
  presentMode: 'Present mode',
  resolution: 'Resolution',
  upscalerVersion: 'Upscaler',
  frameGenerationFactor: 'Frame generation factor',
  captureStatus: 'Capture status',
  captureTimer: 'Capture timer',
  systemTime: 'Time',
  osVersion: 'Operating system',
};

export function kindName(kind: string): string {
  return KINDS[kind]?.[0] ?? kind;
}

export function kindIcon(kind: string): string {
  return KINDS[kind]?.[1] ?? 'box';
}

/** What a tile is called in the list: what it says, else what it reads, else what it is. */
export function tileName(tile: OverlayEditorTileDto): string {
  const text = (name: string) => (typeof tile.fields[name] === 'string' ? (tile.fields[name] as string).trim() : '');

  switch (tile.kind) {
    case 'text':
      return text('text') || kindName(tile.kind);
    case 'metric':
    case 'bar':
    case 'gauge':
    case 'chart': {
      const key = text('key');
      const label = text('label');

      // Some shipped designs put the key where a label would stand.
      return label && label !== key ? label : (READINGS[key] ?? /^vramChipTemp(\d+)$/.exec(key)?.[0].replace('vramChipTemp', 'Memory module ')) || key || kindName(tile.kind);
    }
    default:
      return text('label') || kindName(tile.kind);
  }
}

/** The container a path lies in; empty for the design itself. */
export function parentOf(path: string): string {
  return path.slice(0, Math.max(0, path.lastIndexOf('/')));
}

/** A tile by its path. */
export function tileAt(tiles: readonly OverlayEditorTileDto[], path: string | null): OverlayEditorTileDto | null {
  if (path === null || path === '') {
    return null;
  }

  let siblings = tiles;
  let tile: OverlayEditorTileDto | null = null;

  for (const part of path.split('/')) {
    tile = siblings[Number(part)] ?? null;

    if (!tile) {
      return null;
    }

    siblings = tile.children;
  }

  return tile;
}

/** The tiles of a level: those of the design, or of the container at that path. */
export function tilesOf(tiles: readonly OverlayEditorTileDto[], level: string): readonly OverlayEditorTileDto[] {
  return level === '' ? tiles : (tileAt(tiles, level)?.children ?? []);
}

/** The containers from the design down to a level, the outermost first. */
export function wayTo(tiles: readonly OverlayEditorTileDto[], level: string): readonly OverlayEditorTileDto[] {
  const parts = level === '' ? [] : level.split('/');

  return parts.map((_, index) => tileAt(tiles, parts.slice(0, index + 1).join('/'))).filter((tile) => tile !== null);
}

/**
 * The level a design is opened at. One that is a single container, as most shipped ones are, opens inside it: there
 * is nothing to arrange outside.
 */
export function firstLevel(tiles: readonly OverlayEditorTileDto[]): string {
  let level = '';

  for (let siblings = tiles; siblings.length === 1 && siblings[0].kind === 'container' && siblings[0].children.length > 0 && !siblings[0].locked; ) {
    level = siblings[0].path;
    siblings = siblings[0].children;
  }

  return level;
}

/** Where a level begins in the design: the inner edge of its container. */
export function originOf(tiles: readonly OverlayEditorTileDto[], level: string): { readonly x: number; readonly y: number } {
  const child = tilesOf(tiles, level)[0];

  // A child says where it lies in both; a container without any has no level anybody enters.
  return child ? { x: child.bounds.x - child.frame.x, y: child.bounds.y - child.frame.y } : { x: 0, y: 0 };
}

/** The topmost tile of a level at a point of the design. */
export function hit(tiles: readonly OverlayEditorTileDto[], x: number, y: number): OverlayEditorTileDto | null {
  return (
    [...tiles].reverse().find(({ bounds }) => x >= bounds.x && x <= bounds.x + bounds.width && y >= bounds.y && y <= bounds.y + bounds.height) ?? null
  );
}

/** Whether two frames are the same place. */
export function sameFrame(a: Frame, b: Frame): boolean {
  return a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height;
}

/** A length as a field shows it: without the noise of sums. */
export function shown(length: number): number {
  return Math.round(length * 100) / 100;
}
