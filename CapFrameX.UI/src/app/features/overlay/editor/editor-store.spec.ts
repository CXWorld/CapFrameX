import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { BridgeConnection, BridgeEvent, BridgeEvents } from '../../../core/bridge/bridge-events';
import { OverlayEditorDto, OverlayEditorTileDto } from '../../../data-access/overlay-editor-client';
import { OverlayEditorStore } from './editor-store';

const FRAME = { x: 0, y: 0, width: 100, height: 40 };

function tile(path: string, kind = 'metric', children: OverlayEditorTileDto[] = []): OverlayEditorTileDto {
  return { path, kind, frame: FRAME, bounds: FRAME, locked: false, fixedHeight: false, fields: {}, editable: [], reading: null, secondReading: null, colors: [], picture: null, group: null, chart: null, children };
}

const TILES = [tile('0'), tile('1', 'container', [tile('1/0'), tile('1/1')]), tile('2')];

function session(revision: number, more: Partial<OverlayEditorDto> = {}): OverlayEditorDto {
  return {
    id: 'e1',
    profileId: 'p1',
    revision,
    dirty: revision > 1,
    canUndo: revision > 1,
    canRedo: false,
    document: { layout: 'canvas', width: 400, canvasHeight: 300, ownWidth: 400, columns: 2, scale: 1, gap: 8, padding: 12, radius: 6, gridSize: 8, showGrid: true, snapToGrid: true, fullWidth: false, edge: 'anchor', pixelShiftEnabled: false, pixelShiftInterval: 180, pixelShiftRadius: 6, fontFamily: 'Segoe UI', tileOpacity: 1, palette: [] },
    tiles: TILES,
    selection: [],
    ...more,
  };
}

const ROUTE = '/api/overlay/editor';
const SOURCE = { key: 'fps', name: 'Frame rate', unit: 'FPS', category: 'Frames', device: null, isText: false, available: true };
const GROUP = { key: 'role:cpu-loads', name: 'CPU core / thread loads', unit: '%', members: [] };
const NUDGE = { op: 'nudge', paths: ['0'], x: 1, y: 0 } as const;

/** Lets the edits that wait for each other go on. */
const settle = () => new Promise((done) => setTimeout(done));

describe('OverlayEditorStore', () => {
  let store: OverlayEditorStore;
  let http: HttpTestingController;
  let events: Subject<BridgeEvent>;
  let connection: ReturnType<typeof signal<BridgeConnection>>;

  beforeEach(async () => {
    events = new Subject<BridgeEvent>();
    connection = signal<BridgeConnection>('open');
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        OverlayEditorStore,
        { provide: BridgeEvents, useValue: { events, connection, connect: () => undefined } },
      ],
    });
    store = TestBed.inject(OverlayEditorStore);
    http = TestBed.inject(HttpTestingController);

    const opened = store.open('p1');

    http.expectOne({ method: 'POST', url: ROUTE }).flush(session(1));
    await opened;
    TestBed.tick();
    http.expectOne('/api/overlay/sources').flush({ sources: [SOURCE], groups: [GROUP] });
  });

  afterEach(() => http.verify());

  const changed = (revision: number | null, id = 'e1') => events.next({ type: 'overlay.editorChanged', version: 1, sequence: 1, timestamp: '', payload: { id, revision } });

  it('knows what a tile can read once the service has found it', () => {
    expect(store.sources()).toEqual([SOURCE]);
    expect(store.groups()).toEqual([GROUP]);
  });

  it('asks once for the fonts', () => {
    store.lookForFonts();
    http.expectOne('/api/overlay/fonts').flush({ fonts: [{ name: 'Consolas', everywhere: true }] });
    store.lookForFonts();
    expect(store.fonts()).toEqual([{ name: 'Consolas', everywhere: true }]);
  });

  it('shows the fields of a tile to who chooses one', () => {
    for (const choose of [() => store.select('1/1'), () => store.toggle('1/0'), () => store.leave()]) {
      store.inspected.set('design');
      choose();
      expect(store.inspected()).toBe('tile');
    }
  });

  it('sends edits one after the other, each on the revision the last one left', async () => {
    const first = store.edit([NUDGE]);
    const second = store.edit([NUDGE], true);

    await settle();
    const one = http.expectOne(`${ROUTE}/e1/edit`);
    expect(one.request.body).toEqual({ revision: 1, operations: [NUDGE], continues: false });
    one.flush(session(2, { selection: ['2'] }));
    expect(await first).toBe(true);
    expect(store.selected()?.path).toBe('2');

    await settle();
    const two = http.expectOne(`${ROUTE}/e1/edit`);
    expect(two.request.body).toEqual({ revision: 2, operations: [NUDGE], continues: true });
    two.flush({ detail: 'It is locked.' }, { status: 422, statusText: 'Refused' });
    expect(await second).toBe(false);
    expect(store.problem()).toBe('It is locked.');
    expect(store.session()?.revision).toBe(2);
  });

  it('knows the level and the tile, and keeps both through what others change', async () => {
    store.enter('1');
    expect([store.level(), store.selected()?.path, store.tiles().length]).toEqual(['1', '1/0', 2]);
    store.select('1/1');

    // Another window took the first tile away: the second one has its place.
    changed(5);
    await settle();
    http.expectOne(`${ROUTE}/e1`).flush(session(5));
    await settle();
    expect(store.selected()?.path).toBe('1/1');

    // Then the container.
    changed(6);
    await settle();
    http.expectOne(`${ROUTE}/e1`).flush(session(6, { tiles: [tile('0')] }));
    await settle();
    expect([store.level(), store.selected()?.path]).toEqual(['', '0']);

    // What this window did itself is not asked for again, nor another session.
    changed(6);
    changed(9, 'e2');
    await settle();

    store.select('7');
    expect(store.selected()?.path).toBe('0');
  });

  it('stays where the user went while an edit was on its way', async () => {
    store.select('1/1');

    const edit = store.edit([NUDGE]);

    await settle();
    store.leave();
    http.expectOne(`${ROUTE}/e1/edit`).flush(session(2, { selection: ['1/1'] }));
    await edit;
    expect([store.level(), store.selected()?.path]).toEqual(['', '1']);
  });

  it('goes back to the container it leaves', () => {
    store.enter('1');
    store.leave();
    expect([store.level(), store.selected()?.path]).toEqual(['', '1']);
    store.leave();
    expect(store.level()).toBe('');
    store.enter('0');
    expect(store.level()).toBe('');
  });

  it('reads the design again after an edit on an older revision', async () => {
    const edit = store.edit([NUDGE]);

    await settle();
    http.expectOne(`${ROUTE}/e1/edit`).flush({ detail: 'Edited in another window.' }, { status: 409, statusText: 'Conflict' });
    await settle();
    http.expectOne(`${ROUTE}/e1`).flush(session(4));
    expect(await edit).toBe(false);
    expect([store.session()?.revision, store.conflict(), store.problem()]).toEqual([4, false, 'Edited in another window.']);
  });

  it('asks before it writes over a profile that was changed elsewhere', async () => {
    const save = store.save();

    await settle();
    expect(store.busy()).toBe(true);
    http.expectOne(`${ROUTE}/e1/save`).flush({ detail: 'Changed elsewhere.' }, { status: 409, statusText: 'Conflict' });
    await settle();
    // The session is the one the page knows, so it is the profile that changed.
    http.expectOne(`${ROUTE}/e1`).flush(session(1));
    expect(await save).toBe(false);
    expect([store.conflict(), store.busy()]).toEqual([true, false]);

    const again = store.save(true);

    await settle();
    const request = http.expectOne(`${ROUTE}/e1/save`);
    expect(request.request.body).toEqual({ revision: 1, overwrite: true });
    request.flush(session(2, { dirty: false }));
    expect(await again).toBe(true);
    expect(store.conflict()).toBe(false);
  });

  it('opens the design again when the service comes back without the session, and says what was lost', async () => {
    const edit = store.edit([NUDGE]);

    await settle();
    http.expectOne(`${ROUTE}/e1/edit`).flush(session(2));
    await edit;

    connection.set('reconnecting');
    TestBed.tick();
    connection.set('open');
    TestBed.tick();
    http.expectOne(`${ROUTE}/e1`).flush({}, { status: 404, statusText: 'Gone' });
    await settle();
    http.expectOne({ method: 'POST', url: ROUTE }).flush(session(1, { id: 'e2' }));
    await settle();
    expect(store.session()?.id).toBe('e2');
    expect(store.problem()).toContain('are lost');
  });

  it('selects several tiles of one level, and one always', async () => {
    const chosen = () => store.selection().map(({ path }) => path);

    store.select('0');
    store.toggle('0');
    expect(chosen()).toEqual(['0']);
    store.toggle('2');
    store.toggle('1');
    store.toggle('1/0');
    expect([store.several(), chosen(), store.selected()?.path]).toEqual([true, ['0', '1', '2'], '1']);

    // For an edit the one whose fields are shown comes last. Taken out, it is the one before it.
    expect(store.paths()).toEqual(['0', '2', '1']);
    store.toggle('1');
    expect([chosen(), store.selected()?.path]).toEqual([['0', '2'], '2']);

    // What an edit leaves selected, its last one shown; and another level has another selection.
    const edit = store.edit([NUDGE]);

    await settle();
    http.expectOne(`${ROUTE}/e1/edit`).flush(session(2, { selection: ['2', '0'] }));
    await edit;
    expect([chosen(), store.selected()?.path]).toEqual([['0', '2'], '0']);
    store.enter('1');
    expect(chosen()).toEqual(['1/0']);
    store.leave();
    expect(chosen()).toEqual(['1']);

    // Only of a container an edit says that what it holds keeps its size.
    store.scaleContents.set(false);
    expect([store.keeping('0'), store.keeping('1')]).toEqual([{}, { keepContents: true }]);
  });

  it('says why a design does not open, and when another window closed it', async () => {
    changed(null);
    await settle();
    expect([store.session(), store.failure()]).toEqual([null, 'The design was closed in another window.']);

    const opened = store.open('p9');

    http.expectOne({ method: 'POST', url: ROUTE }).flush({ detail: 'There is no overlay.' }, { status: 404, statusText: 'Not found' });
    await opened;
    expect(store.failure()).toBe('There is no overlay.');
  });

  it('ends the session with the edits nobody saved', async () => {
    const discarded = store.discard();

    http.expectOne({ method: 'DELETE', url: `${ROUTE}/e1` }).flush(null, { status: 204, statusText: 'Gone' });
    await discarded;
    expect(store.session()).toBeNull();

    // The service says so as well, which is no news here.
    changed(null);
    await settle();
    expect(store.failure()).toBeNull();
    expect(await store.edit([NUDGE])).toBe(false);
  });
});
