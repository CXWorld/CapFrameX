import { Page, Request } from '@playwright/test';
import { deflateSync } from 'node:zlib';

/**
 * The overlay's endpoints, answered here: the designs, the user's profiles, the state, the settings
 * and the previews. Registered after `stubService`, so they win over it for their paths.
 *
 * A preview is a real picture of the size the service would send - the design's own, or smaller where
 * it does not fit - with a plain panel in it: what is checked is where the page puts it and what it
 * asks for, not the renderer, which has its own tests in the service and in the OSD.
 */

export interface OverlayFixture {
  profiles: { id: string; name: string; modifiedUtc: string; revision: string }[];
  state: Record<string, unknown>;
  placement: Record<string, unknown>;

  /** The bodies of the commands, in order. */
  readonly commands: Record<string, unknown>[];

  /** The bodies of the changes of the settings. */
  readonly patches: Record<string, unknown>[];

  /** What was asked of the previews, the list's pictures included. */
  readonly previews: Record<string, unknown>[];

  /** What profiles were made of. */
  readonly created: Record<string, unknown>[];

  /** The sentence the next change is refused with, instead of being made. */
  refuse: string | null;
}

export interface OverlayStubOptions {
  /** Why this machine has no overlay. */
  unavailable?: string;

  /** Why this service draws no previews. */
  noPreview?: string;

  /** Why this service edits no designs. */
  noEditor?: string;
  profiles?: string[];

  /** What the service says of a design file that is imported; without it, that there is nothing to say. */
  import?: { changed?: boolean; devices?: unknown[]; missing?: unknown[] };

  /** The game a live preview shows. */
  game?: string;
  state?: Record<string, unknown>;

  /** The ways to the screen and the displays; without it those of Linux. */
  ways?: { deliveries: string[]; displays: { id: string; name: string; width: number; height: number; primary: boolean }[] };
  theme?: 'dark' | 'light';
}

const PRESETS = [
  ['Capture-Session', 'Capture Session'],
  ['Performance-Strip', 'Performance Strip'],
  ...Array.from({ length: 14 }, (_, index) => [`Design-${index + 1}`, `Shipped design ${index + 1} - GeForce RTX + Ryzen`]),
].map(([id, name]) => ({ id, name }));

const OFF = {
  available: true,
  unavailableReason: null,
  profileId: null,
  profileName: null,
  visible: false,
  state: 'off',
  detail: null,
  deliveryPath: null,
  targetProcessId: null,
  targetProcessName: null,
  width: null,
  height: null,
  unboundKeys: [],
};

/** The design's own size; the strip is the one that spans the screen. */
function ownSize(id: unknown): { width: number; height: number } {
  return id === 'Performance-Strip' ? { width: 1920, height: 330 } : { width: 360, height: 680 };
}

/** How the service lays a preview out. */
function layoutOf(body: Record<string, unknown>) {
  // The design of the editor's stub is 400 x 300.
  const own = body['editorId'] ? { width: 400, height: 300 } : ownSize(body['profileId']);
  const zoom = Number(body['zoomPercent'] ?? 100) / 100;
  const width = body['width'] as number | undefined;
  const height = body['height'] as number | undefined;
  const scale = Math.min(1, (width ?? Infinity) / (own.width * zoom), (height ?? Infinity) / (own.height * zoom));
  const panel = { x: 0, y: 0, width: own.width * zoom * scale, height: own.height * zoom * scale };

  return {
    width: width ?? Math.ceil(panel.width),
    height: height ?? Math.ceil(panel.height),
    scale,
    panel,
    tiles: [],
    problem: null,
    fullWidth: own.width === 1920,
    edge: own.width === 1920 ? 'bottom' : null,
  };
}

/** Answers everything the overlay view asks for. */
export async function stubOverlay(page: Page, options: OverlayStubOptions = {}): Promise<OverlayFixture> {
  const fixture: OverlayFixture = {
    profiles: (options.profiles ?? []).map((name, index) => profile(`profile-${index + 1}`, name)),
    state: { ...OFF, ...(options.unavailable ? { available: false, unavailableReason: options.unavailable } : {}), ...options.state },
    placement: { zoomPercent: 100, scaleWithResolution: false, anchor: 'topLeft', marginX: 30, marginY: 30, delivery: 'inGame', display: null },
    commands: [],
    patches: [],
    previews: [],
    created: [],
    refuse: null,
  };
  const answer = (body: unknown, status = 200) => ({ status, contentType: 'application/json', body: JSON.stringify(body) });
  const refusal = (detail: string, status: number) => answer({ title: 'Not changed.', detail, status }, status);
  const refused = () => {
    const reason = fixture.refuse;

    fixture.refuse = null;

    return reason;
  };

  await page.route('**/api/capabilities', (route) =>
    route.fulfill(
      answer({
        platform: 'linux',
        osDescription: 'stub',
        processArchitecture: 'X64',
        capabilities: [
          { id: 'overlay', name: 'Overlay', scope: 'overlay', ...capability(options.unavailable) },
          { id: 'overlay.preview', name: 'Overlay preview', scope: 'overlay', ...capability(options.noPreview) },
          { id: 'overlay.editor', name: 'Overlay editor', scope: 'overlay', ...capability(options.noEditor) },
        ],
      }),
    ),
  );

  await page.route('**/api/settings', (route) => {
    const request = route.request();

    if (request.method() === 'PATCH') {
      const patch = request.postDataJSON() as Record<string, Record<string, unknown>>;
      const reason = refused();

      fixture.patches.push(patch);

      if (reason) {
        return route.fulfill(refusal(reason, 400));
      }

      Object.assign(fixture.placement, patch['overlay'] ?? {});
      fixture.placement['display'] ||= null;
    }

    return route.fulfill(
      answer({
        analysis: {},
        paths: { captureDirectory: '' },
        appearance: { theme: options.theme ?? 'dark', adaptToDesktop: true },
        import: { offered: true },
        capture: { hideOverlayWhileCapturing: true },
        overlay: fixture.placement,
      }),
    );
  });

  await page.route('**/api/overlay/**', (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const id = path.startsWith('/api/overlay/profiles/') ? decodeURIComponent(path.slice('/api/overlay/profiles/'.length)) : null;

    switch (`${request.method()} ${id === null ? path : '/api/overlay/profiles/{id}'}`) {
      case 'GET /api/overlay/presets':
        return route.fulfill(answer({ presets: PRESETS }));
      case 'GET /api/overlay/ways':
        return route.fulfill(answer(options.ways ?? { deliveries: options.unavailable ? [] : ['inGame', 'off'], displays: [] }));
      case 'GET /api/overlay/profiles':
        return route.fulfill(answer({ profiles: fixture.profiles }));
      case 'GET /api/overlay/editor':
        return route.fulfill(answer({ sessions: [] }));
      case 'GET /api/overlay/state':
        return route.fulfill(answer(fixture.state));
      case 'POST /api/overlay/active':
        return route.fulfill(activate(request));
      case 'POST /api/overlay/preview': {
        const body = request.postDataJSON() as Record<string, unknown>;
        const layout = layoutOf(body);

        fixture.previews.push(body);

        return route.fulfill({
          status: 200,
          contentType: 'image/png',
          headers: body['live'] ? { 'CapFrameX-Preview-Game': encodeURIComponent(options.game ?? '') } : {},
          body: picture(layout.width, layout.height),
        });
      }
      case 'POST /api/overlay/import': {
        const { design } = request.postDataJSON() as { design: { name: string } };

        return route.fulfill(answer({ name: design.name, changed: false, devices: [], missing: [], ...options.import }));
      }
      case 'POST /api/overlay/preview/layout':
        return route.fulfill(answer(layoutOf(request.postDataJSON() as Record<string, unknown>)));
      case 'POST /api/overlay/profiles':
        return route.fulfill(create(request));
      case 'GET /api/overlay/profiles/{id}':
        return route.fulfill(answer({ ...found(id!), design: { version: 1, name: found(id!).name, root: { type: 'panel' } } }));
      case 'PATCH /api/overlay/profiles/{id}': {
        const { name } = request.postDataJSON() as { name: string };

        fixture.profiles = fixture.profiles.map((known) => (known.id === id ? { ...known, name, revision: `${known.revision}+` } : known));

        return route.fulfill(answer({ ...found(id!), design: {} }));
      }
      case 'DELETE /api/overlay/profiles/{id}':
        fixture.profiles = fixture.profiles.filter((known) => known.id !== id);

        if (fixture.state['profileId'] === id) {
          fixture.state = { ...OFF };
        }

        return route.fulfill({ status: 204 });
      default:
        return route.fulfill(answer({}, 404));
    }
  });

  return fixture;

  function found(id: string) {
    return fixture.profiles.find((known) => known.id === id)!;
  }

  function activate(request: Request) {
    const command = request.postDataJSON() as { profileId?: string; visible?: boolean };
    const reason = refused();

    fixture.commands.push(command as Record<string, unknown>);

    if (reason) {
      return refusal(reason, 409);
    }

    if (command.profileId === '') {
      fixture.state = { ...OFF };
    } else {
      const active = command.profileId ?? String(fixture.state['profileId']);
      const visible = command.visible ?? Boolean(fixture.state['visible']);

      fixture.state = {
        ...fixture.state,
        profileId: active,
        profileName: [...PRESETS, ...fixture.profiles].find((design) => design.id === active)?.name,
        visible,
        state: visible ? 'drawing' : 'hidden',
        deliveryPath: 'vulkanLayer',
        targetProcessId: 4242,
        targetProcessName: 'vkcube',
        width: 2560,
        height: 1440,
      };
    }

    return answer(fixture.state);
  }

  function create(request: Request) {
    const body = request.postDataJSON() as { name?: string; copyOf?: string; design?: { name: string } };
    const name = body.name ?? body.design?.name ?? 'Overlay';

    fixture.created.push(body);

    if (fixture.profiles.some((known) => known.name === name)) {
      return refusal(`There is already a profile named ${name}.`, 409);
    }

    const made = profile(`profile-${fixture.profiles.length + 1}`, name);

    fixture.profiles = [...fixture.profiles, made];

    return answer({ ...made, design: {} }, 201);
  }
}

function profile(id: string, name: string) {
  return { id, name, modifiedUtc: '2026-12-01T16:10:00Z', revision: 'r1' };
}

function capability(reason: string | undefined) {
  return reason ? { state: 'unavailable', reason } : { state: 'available', reason: null };
}

const pictures = new Map<string, Buffer>();

/** A PNG of that size: a dark panel with a blue head. */
function picture(width: number, height: number): Buffer {
  const key = `${width}x${height}`;
  const known = pictures.get(key);

  if (known) {
    return known;
  }

  const row = 1 + width * 4;
  const raw = Buffer.alloc(row * height);

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      raw.writeUInt32BE(y < height / 8 ? 0x0271f9ff : 0x0a101aff, y * row + 1 + x * 4);
    }
  }

  const header = Buffer.alloc(13);

  header.writeUInt32BE(width, 0);
  header.writeUInt32BE(height, 4);
  // Eight bits for each of red, green, blue and alpha, not interlaced.
  header.set([8, 6, 0, 0, 0], 8);

  const made = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', header),
    chunk('IDAT', deflateSync(raw, { level: 1 })),
    chunk('IEND', Buffer.alloc(0)),
  ]);

  pictures.set(key, made);

  return made;
}

function chunk(type: string, data: Buffer): Buffer {
  const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
  const whole = Buffer.alloc(body.length + 8);

  whole.writeUInt32BE(data.length, 0);
  body.copy(whole, 4);
  whole.writeUInt32BE(checksum(body), body.length + 4);

  return whole;
}

/** The CRC-32 of a PNG chunk. */
function checksum(data: Buffer): number {
  let crc = 0xffffffff;

  for (const byte of data) {
    crc ^= byte;

    for (let bit = 0; bit < 8; bit++) {
      crc = (crc >>> 1) ^ (crc & 1 ? 0xedb88320 : 0);
    }
  }

  return (crc ^ 0xffffffff) >>> 0;
}
