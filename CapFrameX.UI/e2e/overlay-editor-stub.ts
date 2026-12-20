import { Page } from '@playwright/test';

import { OverlayChartLineDto, OverlayFontDto, OverlayGroupDto, OverlayNewTileDto, OverlaySourceDto, OverlaySourceGroupDto, OverlayTemplateDto } from '../src/app/data-access/overlay-editor-client';

/**
 * The editing sessions of the service, answered here. It does what it is told with the tiles of one made-up design,
 * without the rules: those are 1.x's and have their tests in the service. A tile lands on a grid of 8 here, and at the
 * left edge with a line that says so.
 *
 * Register it after `stubOverlay`, whose paths it lies among.
 */

interface Frame {
  x: number;
  y: number;
  width: number;
  height: number;
}

interface Tile {
  kind: string;
  fields: Record<string, unknown>;
  frame: Frame;
  locked?: boolean;
  fixedHeight?: boolean;
  group?: OverlayGroupDto;

  /** The lines of a chart that has several. */
  lines?: OverlayChartLineDto[];
  children: Tile[];
}

export interface Design {
  document: Record<string, unknown>;
  tiles: Tile[];
}

type Operation = Record<string, unknown> & {
  op: string;
  path?: string;
  paths?: string[];
  parent?: string;
  values?: Record<string, unknown>;
  frame?: Frame;
  tile?: OverlayNewTileDto;
  parts?: number[];
  members?: { index: number; shown?: boolean; label?: string }[];
};

export interface OverlayEditorFixture {
  design: Design;
  revision: number;

  /** The bodies of the edits, in order. */
  readonly edits: { revision: number; operations: Operation[]; continues: boolean }[];

  /** What was asked while a tile was in the hand. */
  readonly snaps: Record<string, unknown>[];
  readonly saves: Record<string, unknown>[];
  closed: number;

  /** The overlays whose tiles were asked for. */
  readonly looked: string[];

  /** What a tile can read; null lets the answer wait, as a service does that still looks for the hardware. */
  sources: OverlaySourceDto[] | null;

  /** What an answer to an edit waits for, as it does for a service that is busy. */
  answers: Promise<void> | null;

  /** The sentence and the status the next change is refused with, instead of being made. */
  refuse: { detail: string; status: number } | null;
}

const reading = (key: string, name: string, unit: string, category: string, more: Partial<OverlaySourceDto> = {}): OverlaySourceDto => ({
  key,
  name,
  unit,
  category,
  device: null,
  isText: false,
  available: true,
  ...more,
});

const SOURCES: OverlaySourceDto[] = [
  reading('fps', 'Frame rate', 'FPS', 'Frames'),
  reading('displayTime', 'Display time', 'ms', 'Frames', { available: false }),
  reading('gpuNameShort', 'GPU name, short', '', 'GPU', { isText: true }),
  reading('gpuTemp', 'GPU temperature', '°C', 'GPU'),
  reading('gpuHotSpot', 'GPU hot spot', '°C', 'GPU'),
  reading('sensor:RTX%205080/Temperature/GPU%20Core', 'GPU Core', '°C', 'Temperatures', { device: 'RTX 5080', meaning: 'gpuTemp' }),
  reading('sensor:RTX%205080/Clock/GPU%20Core', 'GPU Core', 'MHz', 'Clocks', { device: 'RTX 5080' }),
];

const cores = (key: string, name: string, unit: string, count: number): OverlaySourceGroupDto => ({
  key,
  name,
  unit,
  members: Array.from({ length: count }, (_, core) => ({ key: `${key}/${core + 1}`, name: `Core #${core + 1}` })),
});

const GROUPS: OverlaySourceGroupDto[] = [cores('role:cpu-loads', 'CPU core / threads', '%', 3), cores('role:cpu-clocks', 'CPU core clocks', 'MHz', 2)];

const TEMPLATES: OverlayTemplateDto[] = [
  { id: 'empty', name: 'Empty', category: 'Empty', description: 'The frame rate.' },
  { id: 'benchmark', name: 'Benchmark', category: 'Essentials', description: 'Two columns.' },
  { id: 'compact', name: 'Compact', category: 'Essentials', description: 'Four compact tiles.' },
  { id: 'thermals', name: 'Thermals', category: 'Hardware', description: 'Temperatures.' },
];

const FONTS: OverlayFontDto[] = [
  { name: 'Arial', everywhere: false },
  { name: 'Consolas', everywhere: true },
  { name: 'Segoe UI', everywhere: true },
];

/** The fields of the kinds the tests use, as the service names them. */
const FIELDS: Record<string, string[]> = {
  metric: ['kind', 'label', 'key', 'unit', 'digits', 'valueSize', 'align', 'labelPosition', 'labelSize', 'unitSize', 'valueScale', 'valueFormat', 'secondaryKey', 'padding', 'borderWidth'],
  gauge: ['kind', 'label', 'key', 'unit', 'digits', 'minimum', 'maximum', 'startAngle', 'sweepAngle', 'thickness', 'gaugeValueSize', 'showValue', 'padding', 'borderWidth'],
  text: ['kind', 'label', 'text', 'valueSize', 'align', 'padding', 'borderWidth'],
  container: ['label', 'padding', 'borderWidth'],
  image: ['label', 'dataUri', 'fit', 'opacity', 'padding', 'borderWidth'],
  runHistory: ['kind', 'label', 'valueSize', 'runs', 'showResult', 'showDeviation', 'padding', 'borderWidth'],
  chart: ['kind', 'label', 'unit', 'showBackground', 'showBorder', 'showLabels', 'currentValue', 'showGridLines', 'chartLineWidth', 'chartBorderWidth', 'padding', 'borderWidth'],
  group: ['label', 'groupKey', 'groupDisplay', 'groupBarOrientation', 'groupBarWidth', 'groupBarHeight', 'groupRows', 'groupShowValues', 'groupByCoreType', 'groupShowLabels', 'unit', 'digits', 'padding'],
};

/** Their colours: the field, what it colours, the default. */
const COLORS: Record<string, [string, string, string][]> = {
  metric: [
    ['labelColor', 'Label', '#A0A8B4FF'],
    ['valueColor', 'Value', '#FFFFFFFF'],
    ['backgroundColor', 'Background', '#10141CFF'],
  ],
  gauge: [
    ['accentColor', 'Arc', '#0271F9FF'],
    ['trackColor', 'Track', '#3A3A4A80'],
  ],
};

/** The padding of the one container. */
const PADDING = 10;

function tile(kind: string, label: string, x: number, y: number, width: number, height: number, more: Partial<Tile> = {}): Tile {
  return { kind, fields: { label, key: 'fps', unit: 'FPS', digits: 0, valueSize: 30, labelPosition: 'top' }, frame: { x, y, width, height }, children: [], ...more };
}

const START: Design = {
  document: {
    layout: 'canvas',
    width: 400,
    canvasHeight: 300,
    ownWidth: 400,
    columns: 2,
    scale: 1,
    gap: 8,
    padding: PADDING,
    radius: 6,
    gridSize: 8,
    showGrid: true,
    snapToGrid: true,
    fullWidth: false,
    edge: 'anchor',
    pixelShiftEnabled: false,
    pixelShiftInterval: 180,
    pixelShiftRadius: 6,
    fontFamily: 'Segoe UI',
    tileOpacity: 1,
    palette: ['#FFFFFFFF', '#0271F9FF', '#D9FF8A80'],
  },
  tiles: [
    tile('metric', 'Frame rate', 0, 0, 200, 80),
    tile('container', 'Hardware', 0, 100, 400, 120, { children: [tile('metric', 'GPU', 0, 0, 100, 40), tile('metric', 'CPU', 120, 0, 100, 40)] }),
    tile('runHistory', 'Runs', 208, 0, 192, 80, { fixedHeight: true }),
  ],
};

/** A design with a group of four bars, of which this PC has three. */
export const WITH_GROUP: Design = {
  ...START,
  tiles: [
    ...START.tiles,
    tile('group', 'Cores', 0, 230, 200, 60, {
      fields: { label: 'Cores', groupKey: 'role:cpu-loads', groupDisplay: 'bar', unit: '%', digits: 0 },
      group: {
        readings: { key: 'role:cpu-loads', name: 'CPU core / threads' },
        members: [1, 2, 4].map((core) => ({ key: `role:cpu-loads/${core}`, name: `No. ${core}`, label: `C${core}`, shown: core !== 2 })),
        bars: { width: 40, drawnWidth: 40, height: 8, columns: 2, rows: 1, rowChoices: [1, 2] },
        canFit: true,
      },
    }),
  ],
};

/** A design with a chart of a single line. */
export const WITH_CHART: Design = {
  ...START,
  document: { ...START.document, scale: 1.5 },
  tiles: [...START.tiles, tile('chart', 'Frame times', 0, 230, 200, 60, { fields: { label: 'Frame times', key: 'frametimes', unit: 'ms' } })],
};

/** A design that arranges its tiles itself, in two columns. */
export const IN_COLUMNS: Design = {
  ...START,
  document: { ...START.document, layout: 'grid', width: 420 },
  tiles: [
    tile('metric', 'Frame rate', 0, 0, 200, 80, { fields: { label: 'Frame rate', key: 'fps', unit: 'FPS', digits: 0, labelPosition: 'top', columnSpan: 1 } }),
    tile('chart', 'Frame times', 0, 100, 400, 120, { fields: { label: 'Frame times', key: 'frametimes', unit: 'ms', columnSpan: 2, height: 80 } }),
  ],
};

const SERIES: Record<string, string> = { frametimes: 'Frametime', displaytimes: 'Display time', framerates: 'FPS', framespersecond: 'FPS (counted)' };

function line(series: string, kind = 'value', color: string | null = null): OverlayChartLineDto {
  return {
    series,
    kind,
    factor: kind === 'stutter' ? 2.5 : null,
    label: kind === 'stutter' ? 'Stutter ×2.5' : SERIES[series],
    color,
    effective: color ?? (kind === 'stutter' ? '#E5534BFF' : '#0271F9FF'),
    seriesChoices: ['frametimes', 'displaytimes'],
    kindChoices: kind === 'stutter' ? ['value', 'stutter'] : ['value'],
  };
}

/** What another overlay has to give. */
const OTHER: Design = { ...START, tiles: [tile('metric', 'Theirs', 0, 0, 200, 80), tile('text', 'Note', 0, 100, 200, 40, { fields: { label: 'Heading', text: 'Their heading' } })] };

export async function stubEditor(page: Page, design: Design = START): Promise<OverlayEditorFixture> {
  const fixture: OverlayEditorFixture = { design: structuredClone(design), revision: 1, edits: [], snaps: [], saves: [], closed: 0, looked: [], sources: SOURCES, answers: null, refuse: null };
  const undo: string[] = [];
  const redo: string[] = [];
  let saved = JSON.stringify(fixture.design);
  let open: string | null = null;
  let selection: string[] = [];

  const session = () => ({
    id: 'e1',
    profileId: open,
    revision: fixture.revision,
    dirty: JSON.stringify(fixture.design) !== saved,
    canUndo: undo.length > 0,
    canRedo: redo.length > 0,
    document: fixture.design.document,
    tiles: described(fixture.design.tiles, '', 0, 0, fixture.design.document['layout'] === 'grid'),
    selection,
  });
  const change = (next: Design) => {
    fixture.design = next;
    fixture.revision++;
  };

  await page.route('**/api/overlay/sources', (route) =>
    fixture.sources ? route.fulfill({ contentType: 'application/json', body: JSON.stringify({ sources: fixture.sources, groups: GROUPS }) }) : undefined,
  );
  await page.route('**/api/overlay/fonts', (route) => route.fulfill({ contentType: 'application/json', body: JSON.stringify({ fonts: FONTS }) }));
  await page.route(/\/api\/overlay\/editor(\/|$)/, (route) => {
    const request = route.request();
    const [, , , , id, command] = new URL(request.url()).pathname.split('/');
    const answer = (body: unknown, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
    const refusal = (detail: string, status: number) => answer({ title: 'The overlay was not edited.', detail, status }, status);

    if (!id) {
      if (request.method() === 'GET') {
        return answer({ sessions: open ? [{ id: 'e1', profileId: open, dirty: session().dirty }] : [] });
      }

      open = (request.postDataJSON() as { profileId: string }).profileId;

      return answer(session());
    }

    if (!open) {
      return refusal('The design is not being edited any more.', 404);
    }

    if (request.method() === 'GET') {
      return answer(session());
    }

    if (request.method() === 'DELETE') {
      open = null;
      fixture.closed++;

      return route.fulfill({ status: 204 });
    }

    const body = request.postDataJSON() as Record<string, unknown>;

    if (command === 'snap') {
      const { frame, gesture, free } = body as unknown as { frame: Frame; gesture: string; free: boolean };
      const round = (value: number) => Math.round(value / 8) * 8;
      const landed = gesture === 'add' ? { x: round(frame.x), y: round(frame.y), width: 96, height: 64 } : gesture === 'move' ? { ...frame, x: round(frame.x), y: round(frame.y) } : { ...frame, width: round(frame.width), height: round(frame.height) };

      fixture.snaps.push(body);

      return answer({ frame: landed, guides: !free && landed.x === 0 ? [{ distance: false, x1: 0, y1: 0, x2: 0, y2: landed.y }] : [] });
    }

    if (fixture.refuse) {
      const { detail, status } = fixture.refuse;

      fixture.refuse = null;

      return refusal(detail, status);
    }

    if (body['revision'] !== fixture.revision) {
      return refusal('The design was edited in another window meanwhile.', 409);
    }

    const before = JSON.stringify(fixture.design);

    if (command === 'edit') {
      const edit = body as unknown as OverlayEditorFixture['edits'][number];

      fixture.edits.push(edit);

      const next = structuredClone(fixture.design);

      for (const operation of edit.operations) {
        selection = apply(next, operation);
      }

      if (!edit.continues) {
        undo.push(before);
      }

      redo.length = 0;
      change(next);
    } else if (command === 'save') {
      fixture.saves.push(body);
      saved = before;
      fixture.revision++;
    } else {
      const [from, to] = command === 'undo' ? [undo, redo] : [redo, undo];
      const step = from.pop();

      if (step) {
        to.push(before);
        change(JSON.parse(step) as Design);
      }
    }

    return fixture.answers ? fixture.answers.then(() => answer(session())) : answer(session());
  });
  await page.route('**/api/overlay/editor/contents/*', (route) => {
    const { tiles, document } = OTHER;

    fixture.looked.push(decodeURIComponent(new URL(route.request().url()).pathname.split('/').at(-1)!));

    return route.fulfill({ contentType: 'application/json', body: JSON.stringify({ document, tiles: described(tiles, '', 0, 0) }) });
  });
  await page.route('**/api/overlay/editor/templates', (route) => route.fulfill({ contentType: 'application/json', body: JSON.stringify({ templates: TEMPLATES }) }));

  return fixture;
}

const named = (key: unknown) => (key ? { key, name: SOURCES.find((source) => source.key === key)?.name ?? key } : null);

function described(tiles: Tile[], parent: string, x: number, y: number, inColumns = false): unknown[] {
  return tiles.map((tile, index) => ({
    path: parent + index,
    kind: tile.kind,
    frame: tile.frame,
    bounds: { ...tile.frame, x: tile.frame.x + x, y: tile.frame.y + y },
    locked: tile.locked === true,
    fixedHeight: tile.fixedHeight === true,
    fields: { ...tile.fields, kind: tile.kind },
    editable: [
      ...(FIELDS[tile.kind] ?? []),
      ...(tile.fields['secondaryKey'] ? ['separator', 'secondaryScale', 'secondaryDigits', 'secondaryUnit'] : []),
      ...(tile.kind === 'chart' && !tile.lines ? ['key'] : []),
      ...(inColumns ? ['columnSpan', ...(tile.kind === 'chart' ? ['height'] : [])] : []),
    ],
    reading: named(tile.fields['key']),
    secondReading: named(tile.fields['secondaryKey']),
    colors: (COLORS[tile.kind] ?? []).map(([field, caption, normal]) => ({
      field,
      caption,
      value: tile.fields[field] ?? null,
      effective: tile.fields[field] ?? normal,
    })),
    picture: tile.kind === 'image' ? { width: 64, height: 32, bytes: 2048 } : null,
    group: tile.group ?? null,
    chart: tile.kind === 'chart' ? { lines: tile.lines ?? [], canAddLine: (tile.lines?.length ?? 1) < 4, canAddThreshold: (tile.lines?.length ?? 1) < 4 } : null,
    children: described(tile.children, `${parent}${index}/`, x + tile.frame.x + PADDING, y + tile.frame.y + PADDING),
  }));
}

/** Does it, and says which tiles are selected afterwards. */
function apply(design: Design, operation: Operation): string[] {
  const paths = operation.paths ?? (operation.path === undefined ? [] : [operation.path]);
  const find = (path: string) => {
    const parts = path.split('/').map(Number);
    let siblings = design.tiles;

    for (const index of parts.slice(0, -1)) {
      siblings = siblings[index].children;
    }

    return { siblings, index: parts.at(-1)!, level: path.slice(0, path.lastIndexOf('/') + 1) };
  };
  const taken = () => {
    const tiles = paths.map((path) => (({ siblings, index }) => ({ siblings, tile: siblings[index] }))(find(path)));

    for (const { siblings, tile } of tiles) {
      siblings.splice(siblings.indexOf(tile), 1);
    }

    return tiles.map(({ tile }) => tile);
  };

  switch (operation.op) {
    case 'addTile': {
      const { kind, key } = operation.tile!;
      const level = operation.path!;
      const tiles = level === '' ? design.tiles : (({ siblings, index }) => siblings[index].children)(find(level));

      // The kind with a capital: nobody gave it another name.
      tiles.push(tile(kind, kind.charAt(0).toUpperCase() + kind.slice(1), 0, 0, 96, 64, { frame: operation.frame ?? { x: 0, y: 0, width: 96, height: 64 } }));
      Object.assign(tiles.at(-1)!.fields, key ? { key } : {}, kind === 'text' ? { text: 'Text' } : {});

      return [`${level === '' ? '' : `${level}/`}${tiles.length - 1}`];
    }
    case 'bindTile': {
      const { siblings, index } = find(paths[0]);
      const source = SOURCES.find(({ key }) => key === operation.tile!.key)!;

      Object.assign(siblings[index].fields, { key: source.key, label: source.name, unit: source.unit });
      break;
    }
    case 'placeTile': {
      const { siblings, index, level } = find(paths[0]);

      if (paths.length > 1) {
        const moved = paths.map((path) => siblings[find(path).index]);
        const x = operation.frame!.x - Math.min(...moved.map(({ frame }) => frame.x));
        const y = operation.frame!.y - Math.min(...moved.map(({ frame }) => frame.y));

        for (const { frame } of moved) {
          frame.x += x;
          frame.y += y;
        }
        break;
      }

      if (operation['copy']) {
        siblings.push({ ...structuredClone(siblings[index]), frame: operation.frame! });

        return [`${level}${siblings.length - 1}`];
      }

      siblings[index].frame = operation.frame!;
      break;
    }
    case 'nudge':
      for (const path of paths) {
        const { siblings, index } = find(path);
        const { frame } = siblings[index];

        siblings[index].frame = { ...frame, x: frame.x + Number(operation['x']), y: frame.y + Number(operation['y']) };
      }
      break;
    case 'updateTile': {
      const { siblings, index } = find(paths[0]);
      const names: Record<string, keyof Frame> = { x: 'x', y: 'y', frameWidth: 'width', frameHeight: 'height' };

      for (const [name, value] of Object.entries(operation.values!)) {
        if (name in names) {
          siblings[index].frame = { ...siblings[index].frame, [names[name]]: value };
        } else if (name === 'locked') {
          siblings[index].locked = value as boolean;
        } else if (name === 'groupKey') {
          const { key, name: called } = GROUPS.find((group) => group.key === value)!;

          siblings[index].group = { ...siblings[index].group!, readings: { key, name: called } };
        } else if (name === 'kind') {
          siblings[index].kind = value as string;
        } else {
          const unit = name === 'key' ? { unit: SOURCES.find(({ key }) => key === value)?.unit } : {};

          siblings[index].fields = { ...siblings[index].fields, [name]: value, ...unit };
        }
      }
      break;
    }
    case 'duplicateTile': {
      const { siblings, index, level } = find(paths[0]);

      siblings.splice(index + 1, 0, structuredClone(siblings[index]));

      return [`${level}${index + 1}`];
    }
    case 'removeTile': {
      const { siblings, index, level } = find(paths[0]);

      taken();

      return siblings.length > 0 ? [`${level}${Math.min(index, siblings.length - 1)}`] : [];
    }
    case 'placeIntoContainer': {
      const { siblings, level } = find(paths[0]);
      const { frame } = siblings[find(paths[0]).index];

      siblings.push(tile('container', 'Container', frame.x, frame.y, 200, 100, { children: taken() }));

      return [`${level}${siblings.length - 1}`];
    }
    case 'moveTile': {
      if (operation.parent !== undefined) {
        const target = operation.parent === '' ? design.tiles : (({ siblings, index }) => siblings[index].children)(find(operation.parent));
        const tiles = operation['copy'] ? paths.map((path) => structuredClone((({ siblings, index }) => siblings[index])(find(path)))) : taken();
        const container = design.tiles.findIndex(({ children }) => children === target);

        target.push(...tiles.map((moved) => ({ ...moved, frame: { ...moved.frame, ...(operation.frame ? { x: operation.frame.x, y: operation.frame.y } : {}) } })));

        return tiles.map((_, place) => `${container < 0 ? '' : `${container}/`}${target.length - tiles.length + place}`);
      }

      const { siblings, index, level } = find(paths[0]);
      const [moved] = siblings.splice(index, 1);

      siblings.splice(Number(operation['index']), 0, moved);

      return [`${level}${operation['index']}`];
    }
    case 'resetColors':
    case 'copyStyle': {
      const { siblings, index } = find(paths[0]);
      const from = siblings[index];
      const copies = operation.op === 'copyStyle';

      for (const tile of copies ? siblings.filter(({ kind }) => kind === from.kind) : [from]) {
        for (const [field] of COLORS[from.kind] ?? []) {
          tile.fields = { ...tile.fields, [field]: copies ? from.fields[field] : null };
        }
      }
      break;
    }
    case 'mergeProfile': {
      const brought = structuredClone(operation.parts?.map((part) => OTHER.tiles[part]) ?? OTHER.tiles);

      design.tiles.push(...brought);

      return brought.map((_, index) => String(design.tiles.length - brought.length + index));
    }
    case 'updateGroupMembers':
    case 'showGroupMembers':
    case 'refreshGroupMembers':
    case 'numberGroupMembers': {
      const { siblings, index } = find(paths[0]);
      const group = siblings[index].group!;
      const members = group.members.map((member, place) => ({
        ...member,
        ...(operation.op === 'showGroupMembers' ? { shown: true } : {}),
        ...(operation.op === 'numberGroupMembers' ? { label: String(place + 1) } : {}),
        ...operation.members?.find((change) => change.index === place),
      }));

      if (operation.op === 'refreshGroupMembers' && members.length === 3) {
        members.push({ key: 'role:cpu-loads/3', name: 'No. 3', label: 'C3', shown: true });
      }

      siblings[index].group = { ...group, members };
      break;
    }
    case 'addChartLine': {
      const { siblings, index } = find(paths[0]);
      const chart = siblings[index];

      chart.lines = [...(chart.lines ?? [line(chart.fields['key'] as string)]), operation.values?.['kind'] ? line('frametimes', 'stutter', '#E5534BFF') : line('displaytimes')];
      break;
    }
    case 'updateChartLine':
    case 'removeChartLine': {
      const { siblings, index } = find(paths[0]);
      const at = operation['index'] as number;
      const lines = siblings[index].lines!;

      siblings[index].lines =
        operation.op === 'updateChartLine'
          ? lines.map((one, place) => (place === at ? { ...one, ...operation.values, ...(operation.values?.['color'] ? { effective: operation.values['color'] as string } : {}) } : one))
          : lines.length > 2
            ? lines.filter((_, place) => place !== at)
            : undefined;
      break;
    }
    case 'fitCanvas':
      Object.assign(design.document, { width: 400, ownWidth: 400, canvasHeight: 236 });
      break;
    case 'enableCanvas':
      design.document['layout'] = 'canvas';
      break;
    case 'setDocument':
      Object.assign(design.document, operation.values, operation.values?.['width'] ? { ownWidth: operation.values['width'] } : {});
      break;
  }

  return paths;
}
