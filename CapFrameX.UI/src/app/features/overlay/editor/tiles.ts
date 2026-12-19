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
      const label = text('label');

      // Some shipped designs put the key where a label would stand.
      return label && label !== text('key') ? label : (tile.reading?.name ?? kindName(tile.kind));
    }
    default:
      return text('label') || (tile.group?.readings.name ?? kindName(tile.kind));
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

/**
 * Where a level begins in the design: the inner edge of its container.
 *
 * @param padding That of a container without one of its own.
 */
export function originOf(tiles: readonly OverlayEditorTileDto[], level: string, padding: number): { readonly x: number; readonly y: number } {
  const container = tileAt(tiles, level);
  const own = container?.fields['padding'];
  const inset = typeof own === 'number' ? own : padding;

  return container ? { x: container.bounds.x + inset, y: container.bounds.y + inset } : { x: 0, y: 0 };
}

/** The topmost tile of a level at a point of the design. */
export function hit(tiles: readonly OverlayEditorTileDto[], x: number, y: number): OverlayEditorTileDto | null {
  return (
    [...tiles].reverse().find(({ bounds }) => x >= bounds.x && x <= bounds.x + bounds.width && y >= bounds.y && y <= bounds.y + bounds.height) ?? null
  );
}

/** The box around frames. */
export function around(frames: readonly Frame[]): Frame {
  const x = Math.min(...frames.map((frame) => frame.x));
  const y = Math.min(...frames.map((frame) => frame.y));

  return {
    x,
    y,
    width: Math.max(...frames.map((frame) => frame.x + frame.width)) - x,
    height: Math.max(...frames.map((frame) => frame.y + frame.height)) - y,
  };
}

/** The containers of a design, each with how deep it lies; the order is that of the list. */
export function containersOf(tiles: readonly OverlayEditorTileDto[], depth = 1): readonly { readonly tile: OverlayEditorTileDto; readonly depth: number }[] {
  return tiles.filter(({ kind }) => kind === 'container').flatMap((tile) => [{ tile, depth }, ...containersOf(tile.children, depth + 1)]);
}

/** Whether two frames are the same place. */
export function sameFrame(a: Frame, b: Frame): boolean {
  return a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height;
}

/** A length as a field shows it: without the noise of sums. */
export function shown(length: number): number {
  return Math.round(length * 100) / 100;
}
