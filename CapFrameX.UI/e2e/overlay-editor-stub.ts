import { Page } from '@playwright/test';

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

type Operation = Record<string, unknown> & { op: string; path?: string; paths?: string[]; values?: Record<string, unknown>; frame?: Frame };

export interface OverlayEditorFixture {
  design: Design;
  revision: number;

  /** The bodies of the edits, in order. */
  readonly edits: { revision: number; operations: Operation[]; continues: boolean }[];

  /** What was asked while a tile was in the hand. */
  readonly snaps: Record<string, unknown>[];
  readonly saves: Record<string, unknown>[];
  closed: number;

  /** The sentence and the status the next change is refused with, instead of being made. */
  refuse: { detail: string; status: number } | null;
}

/** The padding of the one container. */
const PADDING = 10;

function tile(kind: string, label: string, x: number, y: number, width: number, height: number, more: Partial<Tile> = {}): Tile {
  return { kind, fields: { label, key: 'fps' }, frame: { x, y, width, height }, children: [], ...more };
}

const START: Design = {
  document: { layout: 'canvas', width: 400, canvasHeight: 300, scale: 1, gridSize: 8, showGrid: true, snapToGrid: true, fullWidth: false },
  tiles: [
    tile('metric', 'Frame rate', 0, 0, 200, 80),
    tile('container', 'Hardware', 0, 100, 400, 120, { children: [tile('metric', 'GPU', 0, 0, 100, 40), tile('metric', 'CPU', 120, 0, 100, 40)] }),
    tile('runHistory', 'Runs', 208, 0, 192, 80, { fixedHeight: true }),
  ],
};

export async function stubEditor(page: Page, design: Design = START): Promise<OverlayEditorFixture> {
  const fixture: OverlayEditorFixture = { design: structuredClone(design), revision: 1, edits: [], snaps: [], saves: [], closed: 0, refuse: null };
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
      const landed = gesture === 'move' ? { ...frame, x: round(frame.x), y: round(frame.y) } : { ...frame, width: round(frame.width), height: round(frame.height) };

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

  return fixture;
}

function described(tiles: Tile[], parent: string, x: number, y: number): unknown[] {
  return tiles.map((tile, index) => ({
    path: parent + index,
    kind: tile.kind,
    frame: tile.frame,
    bounds: { ...tile.frame, x: tile.frame.x + x, y: tile.frame.y + y },
    locked: tile.locked === true,
    fixedHeight: tile.fixedHeight === true,
    fields: tile.fields,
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
        } else {
          siblings[index].fields = { ...siblings[index].fields, [name]: value };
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
    case 'setDocument':
      Object.assign(design.document, operation.values);
      break;
  }

  return paths;
}
