import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { HostWindowLayout } from '../host/host-window';
import { START_MODE } from '../host/start-mode';
import { AppSettings } from '../settings/app-settings';
import { AppMode, toModeStart, withAppModes } from './app-mode';
import { FakeSettings } from './shell-testing';

const VIEWS = ['capture', 'analysis', 'overlay', 'comparison', 'aggregation', 'sensor', 'report', 'cloud', 'settings'];

describe('AppMode', () => {
  let settings: FakeSettings;
  let layouts: HostWindowLayout[];

  /** When a view is there: at once, unless a test holds it up. */
  let arrival: Promise<boolean>;
  let onTheWay: string[];

  function start(startMode: string | null = null): { mode: AppMode; router: Router } {
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideRouter(
          withAppModes([
            { path: '', pathMatch: 'full', redirectTo: toModeStart },
            ...VIEWS.map((path) => ({ path, children: [], canActivate: [() => (onTheWay.push(path), arrival)] })),
            { path: 'dev/kit', children: [] },
            { path: '**', redirectTo: toModeStart },
          ]),
        ),
        { provide: AppSettings, useValue: settings },
        { provide: START_MODE, useValue: startMode },
      ],
    });

    return { mode: TestBed.inject(AppMode), router: TestBed.inject(Router) };
  }

  beforeEach(() => {
    settings = new FakeSettings();
    layouts = [];
    arrival = Promise.resolve(true);
    onTheWay = [];
    localStorage.clear();
    window.cxHost = { window: { setLayout: (layout) => layouts.push(layout) } };
  });

  afterEach(() => {
    delete window.cxHost;
    document.documentElement.removeAttribute(AppMode.LayoutAttribute);
  });

  it('starts in the full window and lays it out', async () => {
    const { mode, router } = start();
    await router.navigateByUrl('/');
    await TestBed.tick();

    expect(mode.current()).toBe('full');
    expect(router.url).toBe('/analysis');
    expect(document.documentElement.getAttribute(AppMode.LayoutAttribute)).toBe('full');
    expect(layouts.at(-1)).toEqual({ mode: 'full', layout: 'full', width: 1280, height: 800 });
  });

  it('starts in the mode the host names, and the service does not overrule it', async () => {
    const { mode, router } = start('capture');
    await router.navigateByUrl('/');
    await TestBed.tick();

    expect(mode.current()).toBe('capture');
    expect(mode.compact()).toBe(true);
    expect(router.url).toBe('/capture');
    expect(layouts.at(-1)).toEqual({ mode: 'capture', layout: 'compact', width: 420, height: 640 });

    settings.remember('full');
    await TestBed.tick();

    expect(mode.current()).toBe('capture');
  });

  it('tells the host whether the window comes back where it was, once the service has said it', async () => {
    const { mode } = start();
    await TestBed.tick();

    expect(layouts.at(-1)).not.toHaveProperty('remember');

    settings.remember('full');
    await TestBed.tick();
    expect(layouts.at(-1)).toMatchObject({ mode: 'full', remember: true });

    settings.remember('capture', false);
    await TestBed.tick();
    expect(mode.current()).toBe('capture');
    expect(layouts.at(-1)).toMatchObject({ mode: 'capture', remember: false });
  });

  it('ignores a mode it has no profile for', () => {
    const { mode } = start('kiosk');

    expect(mode.current()).toBe('full');
  });

  it('takes the mode the service remembers, and leaves a view the mode hides', async () => {
    const { mode, router } = start();
    await router.navigateByUrl('/comparison');

    settings.remember('overlay');
    await TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(mode.current()).toBe('overlay');
    expect(router.url).toBe('/overlay');
    expect(localStorage.getItem(AppMode.StorageKey)).toBe('overlay');
  });

  it('opens the view of the mode also where the service is quicker than the first view', async () => {
    let arrive: (there: boolean) => void = () => undefined;
    arrival = new Promise((resolve) => (arrive = resolve));
    const { mode, router } = start();
    const first = router.navigateByUrl('/');
    await vi.waitFor(() => expect(onTheWay).toEqual(['analysis']));

    settings.remember('capture');
    await TestBed.tick();
    expect(mode.current()).toBe('capture');

    arrive(true);
    await first;
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(router.url).toBe('/capture');
  });

  it('starts the next time in the mode it saw last, before the service answers', () => {
    localStorage.setItem(AppMode.StorageKey, 'capture');

    expect(start().mode.current()).toBe('capture');
  });

  it('cannot open a view the mode hides', async () => {
    const { router } = start('capture');

    await router.navigateByUrl('/analysis');
    expect(router.url).toBe('/capture');

    await router.navigateByUrl('/settings');
    expect(router.url).toBe('/settings');

    // Not a view of the rail, so not the mode's to forbid.
    await router.navigateByUrl('/dev/kit');
    expect(router.url).toBe('/dev/kit');
  });

  it('saves a switch, opens a compact mode at its view and keeps the view on the way back', async () => {
    const { mode, router } = start();
    await router.navigateByUrl('/settings');

    await mode.choose('capture');
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(settings.saved).toEqual([{ window: { mode: 'capture' } }]);
    expect(router.url).toBe('/capture');

    await mode.choose('full');
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(router.url).toBe('/capture');
    expect(mode.current()).toBe('full');
  });

  it('lets the user switch away from the mode the host named, and then follows the service again', async () => {
    const { mode } = start('capture');

    await mode.choose('overlay');
    settings.remember('full');
    await TestBed.tick();

    expect(mode.current()).toBe('full');
  });
});
