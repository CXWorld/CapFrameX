import { Page } from '@playwright/test';

import { OverlayNewTileDto, OverlaySourceDto, OverlaySourceGroupDto, OverlayTemplateDto } from '../src/app/data-access/overlay-editor-client';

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
  children: Tile[];
}

interface Design {
  document: Record<string, unknown>;
  tiles: Tile[];
}

type Operation = Record<string, unknown> & { op: string; path?: string; paths?: string[]; values?: Record<string, unknown>; frame?: Frame; tile?: OverlayNewTileDto };

export interface OverlayEditorFixture {
  design: Design;
  revision: number;

  /** The bodies of the edits, in order. */
  readonly edits: { revision: number; operations: Operation[]; continues: boolean }[];

  /** What was asked while a tile was in the hand. */
  readonly snaps: Record<string, unknown>[];
  readonly saves: Record<string, unknown>[];
  closed: number;

  /** What a tile can read; null lets the answer wait, as a service does that still looks for the hardware. */
  sources: OverlaySourceDto[] | null;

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
  reading('sensor:RTX%205080/Temperature/GPU%20Core', 'GPU Core', '°C', 'Temperatures', { device: 'RTX 5080' }),
  reading('sensor:RTX%205080/Clock/GPU%20Core', 'GPU Core', 'MHz', 'Clocks', { device: 'RTX 5080' }),
];

const GROUPS: OverlaySourceGroupDto[] = [{ key: 'role:cpu-loads', name: 'CPU core / threads', unit: '%', members: [1, 2, 3].map((core) => ({ key: `role:cpu-loads/${core}`, name: `Core #${core}` })) }];

const TEMPLATES: OverlayTemplateDto[] = [
  { id: 'empty', name: 'Empty', category: 'Empty', description: 'The frame rate.' },
  { id: 'benchmark', name: 'Benchmark', category: 'Essentials', description: 'Two columns.' },
  { id: 'compact', name: 'Compact', category: 'Essentials', description: 'Four compact tiles.' },
  { id: 'thermals', name: 'Thermals', category: 'Hardware', description: 'Temperatures.' },
];

/** The fields of the kinds the tests use, as the service names them. */
const FIELDS: Record<string, string[]> = {
  metric: ['kind', 'label', 'key', 'unit', 'digits', 'valueSize', 'align', 'labelPosition', 'labelSize', 'unitSize', 'valueScale', 'valueFormat', 'secondaryKey', 'padding', 'borderWidth'],
  gauge: ['kind', 'label', 'key', 'unit', 'digits', 'minimum', 'maximum', 'startAngle', 'sweepAngle', 'thickness', 'gaugeValueSize', 'showValue', 'padding', 'borderWidth'],
  text: ['kind', 'label', 'text', 'valueSize', 'align', 'padding', 'borderWidth'],
  container: ['label', 'padding', 'borderWidth'],
  image: ['label', 'dataUri', 'fit', 'opacity', 'padding', 'borderWidth'],
  runHistory: ['kind', 'label', 'valueSize', 'padding', 'borderWidth'],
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
    scale: 1,
    padding: PADDING,
    gridSize: 8,
    showGrid: true,
    snapToGrid: true,
    fullWidth: false,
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

export async function stubEditor(page: Page, design: Design = START): Promise<OverlayEditorFixture> {
  const fixture: OverlayEditorFixture = { design: structuredClone(design), revision: 1, edits: [], snaps: [], saves: [], closed: 0, sources: SOURCES, refuse: null };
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
    tiles: described(fixture.design.tiles, '', 0, 0),
    selection,
  });
  const change = (next: Design) => {
    fixture.design = next;
    fixture.revision++;
  };

  await page.route('**/api/overlay/sources', (route) =>
    fixture.sources ? route.fulfill({ contentType: 'application/json', body: JSON.stringify({ sources: fixture.sources, groups: GROUPS }) }) : undefined,
  );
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

    return answer(session());
  });
  await page.route('**/api/overlay/editor/templates', (route) => route.fulfill({ contentType: 'application/json', body: JSON.stringify({ templates: TEMPLATES }) }));

  return fixture;
}

const named = (key: unknown) => (key ? { key, name: SOURCES.find((source) => source.key === key)?.name ?? key } : null);

function described(tiles: Tile[], parent: string, x: number, y: number): unknown[] {
  return tiles.map((tile, index) => ({
    path: parent + index,
    kind: tile.kind,
    frame: tile.frame,
    bounds: { ...tile.frame, x: tile.frame.x + x, y: tile.frame.y + y },
    locked: tile.locked === true,
    fixedHeight: tile.fixedHeight === true,
    fields: { ...tile.fields, kind: tile.kind },
    editable: [...(FIELDS[tile.kind] ?? []), ...(tile.fields['secondaryKey'] ? ['separator', 'secondaryScale', 'secondaryDigits', 'secondaryUnit'] : [])],
    reading: named(tile.fields['key']),
    secondReading: named(tile.fields['secondaryKey']),
    colors: (COLORS[tile.kind] ?? []).map(([field, caption, normal]) => ({
      field,
      caption,
      value: tile.fields[field] ?? null,
      effective: tile.fields[field] ?? normal,
    })),
    picture: tile.kind === 'image' ? { width: 64, height: 32, bytes: 2048 } : null,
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

      siblings.splice(index, 1);

      return siblings.length > 0 ? [`${level}${Math.min(index, siblings.length - 1)}`] : [];
    }
    case 'moveTile': {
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
    case 'setDocument':
      Object.assign(design.document, operation.values);
      break;
  }

  return paths;
}
