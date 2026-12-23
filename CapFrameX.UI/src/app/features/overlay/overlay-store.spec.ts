import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { BridgeConnection, BridgeEvent, BridgeEvents } from '../../core/bridge/bridge-events';
import { Capabilities } from '../../core/service/capabilities';
import { AppSettings } from '../../core/settings/app-settings';
import { OverlayStateDto } from '../../data-access/overlay-contracts';
import { OverlayStore, fileName } from './overlay-store';

const OFF: OverlayStateDto = {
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

const PRESETS = [
  { id: 'Aqua', name: 'AQUALINE' },
  { id: 'Strip', name: 'Performance Strip' },
];

function profile(id: string, name: string, revision = 'r1') {
  return { id, name, modifiedUtc: '2026-12-19T09:00:00Z', revision };
}

/** A file the user chose; jsdom's cannot be read as text. */
function file(name: string, text: string): File {
  return { name, text: async () => text } as File;
}

describe('OverlayStore', () => {
  let store: OverlayStore;
  let http: HttpTestingController;
  let events: Subject<BridgeEvent>;
  let connection: ReturnType<typeof signal<BridgeConnection>>;
  const settings = { settings: signal<unknown>(null), save: vi.fn(async () => undefined) };

  beforeEach(() => {
    events = new Subject<BridgeEvent>();
    connection = signal<BridgeConnection>('open');

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: BridgeEvents, useValue: { connect: () => undefined, events, connection } },
        { provide: AppSettings, useValue: settings },
        { provide: Capabilities, useValue: { available: () => false, reason: () => 'No editor here.' } },
      ],
    });

    store = TestBed.inject(OverlayStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => TestBed.resetTestingModule());

  function say(type: string, payload: unknown = null): void {
    events.next({ type, version: 1, sequence: 1, timestamp: '', payload });
  }

  function answer(profiles: unknown[] = [], state: Partial<OverlayStateDto> = {}, sessions: unknown[] = []): void {
    http.expectOne('/api/overlay/presets').flush({ presets: PRESETS });
    http.expectOne('/api/overlay/ways').flush({ deliveries: ['inGame', 'off'], displays: [] });
    http.expectOne('/api/overlay/state').flush({ ...OFF, ...state });
    http.expectOne('/api/overlay/profiles').flush({ profiles });
    http.expectOne('/api/overlay/editor').flush({ sessions });
  }

  it('asks nothing until a view holds it, and hears nothing after the last one let go', () => {
    http.verify();

    const release = store.acquire();
    const second = store.acquire();
    answer();
    release();
    say('overlay.stateChanged', { ...OFF, state: 'waiting' });
    expect(store.state()?.state).toBe('waiting');

    second();
    say('overlay.stateChanged', OFF);
    expect(store.state()?.state).toBe('waiting');
    http.verify();
  });

  it('looks at the active design first, and at the first of the user\'s where none is active', () => {
    store.acquire();
    expect(store.selected()).toBeNull();
    answer([profile('mine', 'Mine')], { profileId: 'Strip', profileName: 'Performance Strip', state: 'waiting', visible: true });

    expect(store.selected()?.id).toBe('Strip');
    expect(store.selectedIsActive()).toBe(true);

    store.choose('Aqua');
    expect(store.selected()).toMatchObject({ id: 'Aqua', shipped: true });
    expect(store.selectedIsActive()).toBe(false);

    // Looking at a design asks for nothing: what is in the game stays.
    http.verify();

    store.choose('gone');
    say('overlay.stateChanged', OFF);
    expect(store.selected()).toMatchObject({ id: 'mine', shipped: false });
  });

  it('knows which designs have edits nobody saved, and why none can be edited', () => {
    store.acquire();
    answer([profile('mine', 'Mine')], {}, [{ id: 'e1', profileId: 'mine', dirty: true }, { id: 'e2', profileId: 'other', dirty: false }]);
    expect([...store.unsaved()]).toEqual(['mine']);

    say('overlay.editorChanged', { id: 'e1', revision: 4 });
    http.expectOne('/api/overlay/editor').flush({ sessions: [] });
    expect(store.unsaved().size).toBe(0);
    expect([store.canEdit(), store.whyNoEditor()]).toEqual([false, 'No editor here.']);
  });

  it('takes a way this PC does not have for the usual one, and shows nothing while the overlay is off', () => {
    const overlay = { zoomPercent: 100, scaleWithResolution: false, anchor: 'topLeft', marginX: 30, marginY: 30, display: null };

    settings.settings.set({ overlay: { ...overlay, delivery: 'hookFree' } });
    store.acquire();
    expect(store.delivery()).toBe('hookFree');
    answer();
    expect([store.delivery(), store.canShow()]).toEqual(['inGame', true]);

    settings.settings.set({ overlay: { ...overlay, delivery: 'off' } });
    expect([store.delivery(), store.canShow()]).toEqual(['off', false]);
    settings.settings.set(null);
  });

  it('stops saying that the service does not answer once it does', async () => {
    store.acquire();
    answer();
    TestBed.tick();

    const shown = store.show('Aqua');

    http.expectOne('/api/overlay/active').error(new ProgressEvent('error'));
    await shown;
    expect(store.problem()).not.toBeNull();

    connection.set('reconnecting');
    TestBed.tick();
    connection.set('open');
    TestBed.tick();
    answer();
    expect(store.problem()).toBeNull();

    // What the service refused stays said: it is no less true afterwards.
    const refused = store.show('Aqua');

    http.expectOne('/api/overlay/active').flush({ detail: 'No.' }, { status: 409, statusText: 'Conflict' });
    await refused;
    connection.set('reconnecting');
    TestBed.tick();
    connection.set('open');
    TestBed.tick();
    answer();
    expect(store.problem()).toBe('No.');
  });

  it('leaves out a shipped design whose id the user has: the service shows the user\'s', () => {
    store.acquire();
    answer([profile('Aqua', 'My water')]);

    expect(store.shipped().map((entry) => entry.id)).toEqual(['Strip']);
    expect(store.find('Aqua')).toMatchObject({ name: 'My water', shipped: false });
  });

  it('narrows both lists by what is typed', () => {
    store.acquire();
    answer([profile('mine', 'Strip for streams'), profile('other', 'Other')]);
    store.filter.set(' STRIP ');

    expect(store.matchingOwn().map((entry) => entry.id)).toEqual(['mine']);
    expect(store.matchingShipped().map((entry) => entry.id)).toEqual(['Strip']);
  });

  it('shows, hides and ends the overlay with what the service answers', async () => {
    store.acquire();
    answer();

    const shown = store.show('Aqua');
    const request = http.expectOne('/api/overlay/active');
    expect(request.request.body).toEqual({ profileId: 'Aqua', visible: true });
    expect(store.busy()).toBe(true);
    request.flush({ ...OFF, profileId: 'Aqua', state: 'waiting', visible: true });
    await shown;
    expect(store.activeId()).toBe('Aqua');
    expect(store.busy()).toBe(false);

    const hidden = store.setVisible(false);
    const hide = http.expectOne('/api/overlay/active');
    expect(hide.request.body).toEqual({ visible: false });
    hide.flush({ ...OFF, profileId: 'Aqua', state: 'hidden' });
    await hidden;

    const ended = store.end();
    const end = http.expectOne('/api/overlay/active');
    expect(end.request.body).toEqual({ profileId: '' });
    end.flush(OFF);
    await ended;
    expect(store.activeId()).toBeNull();
  });

  it('says why a command was refused, until the next one', async () => {
    store.acquire();
    answer();

    const shown = store.show('Aqua');
    http
      .expectOne('/api/overlay/active')
      .flush({ title: 'The overlay was not changed.', detail: 'capframex-daemon does not run.' }, { status: 409, statusText: 'Conflict' });
    await shown;
    expect(store.problem()).toBe('capframex-daemon does not run.');
    expect(store.activeId()).toBeNull();

    store.choose('Strip');
    expect(store.problem()).toBeNull();
  });

  it('follows profiles saved elsewhere, and reads everything again when the stream comes back', () => {
    store.acquire();
    TestBed.tick();
    answer([profile('mine', 'Mine')]);
    say('overlay.profilesChanged', { id: 'mine', change: 'updated' });
    http.expectOne('/api/overlay/profiles').flush({ profiles: [profile('mine', 'Renamed', 'r2')] });
    expect(store.find('mine')).toMatchObject({ name: 'Renamed', revision: 'r2' });

    connection.set('reconnecting');
    TestBed.tick();
    http.verify();

    connection.set('open');
    TestBed.tick();
    answer([]);
    expect(store.own()).toEqual([]);
  });

  it('takes a design file as it is, and refuses what is none', async () => {
    store.acquire();
    answer();

    // Digits a number would lose if the file were read and written again.
    const text = '{"version":1,"name":"Über","scale":1.2500000000000000001}';
    const imported = store.import(file('design.json', text));
    const look = await vi.waitFor(() => http.expectOne('/api/overlay/import'));
    expect(look.request.body).toBe(`{"design":${text}}`);
    look.flush({ name: 'Über', changed: false, devices: [], missing: [] });

    // Nothing to say about it, so nobody is asked.
    const request = await vi.waitFor(() => http.expectOne('/api/overlay/profiles'));
    expect(request.request.body).toBe(`{"design":${text},"fit":true}`);
    expect(request.request.headers.get('Content-Type')).toBe('application/json');
    request.flush(profile('Uber', 'Über'));
    await imported;
    http.expectOne('/api/overlay/profiles').flush({ profiles: [profile('Uber', 'Über')] });
    expect(store.selected()?.id).toBe('Uber');

    await store.import(file('notes.txt', 'not json'));
    expect(store.problem()).toBe('notes.txt is not an overlay design.');
    http.verify();
  });

  it('has the settings of 1.x where the service has none yet', () => {
    expect(store.hasPlacement()).toBe(false);
    expect(store.placement()).toMatchObject({ anchor: 'topLeft', marginX: 30, zoomPercent: 100 });

    settings.settings.set({ overlay: { anchor: 'topRight', marginX: 1, marginY: 2, zoomPercent: 80, scaleWithResolution: true } });
    expect(store.hasPlacement()).toBe(true);
    expect(store.placement().anchor).toBe('topRight');
  });

  it('says that there is no overlay where the service knows none', () => {
    store.acquire();

    for (const path of ['presets', 'state', 'profiles']) {
      http.expectOne(`/api/overlay/${path}`).flush('', { status: 404, statusText: 'Not Found' });
    }

    expect(store.loaded()).toBe(true);
    expect(store.selected()).toBeNull();
    expect(store.state()?.unavailableReason).toBe('This service has no overlay.');
  });
});

describe('the name of an exported file', () => {
  it('has nothing in it that Windows or Linux refuse', () => {
    expect(fileName('DUOLINE: Radeon/Ryzen?')).toBe('DUOLINE- Radeon-Ryzen-');
    expect(fileName('Mine...')).toBe('Mine');
    expect(fileName('...')).toBe('Overlay');
  });
});
