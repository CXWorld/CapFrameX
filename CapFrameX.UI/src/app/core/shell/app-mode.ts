import { DOCUMENT, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CanMatchFn, NavigationEnd, RedirectFunction, Router, Routes } from '@angular/router';
import { filter } from 'rxjs';

import { AppModeName } from '../../data-access/window-settings';
import { HostWindow } from '../host/host-window';
import { START_MODE } from '../host/start-mode';
import { AppSettings } from '../settings/app-settings';
import { APP_MODES, AppModeProfile, findAppMode } from './app-modes';
import { RAIL_ITEMS } from './rail-items';

/**
 * The app mode this window is in (UI plan 4a, F9).
 *
 * Where the mode comes from, in order: the host's start parameter (a shortcut, the autostart), the
 * mode the service remembers, the mode this page last saw. The service's is the record - it is
 * where a switch is saved, beside the other settings - and the page's own copy only exists so the
 * first paint is already in the right layout, as the skin does it. A start parameter is not saved:
 * a "CapFrameX Capture" shortcut should not change what a plain start opens. It holds until the
 * user switches.
 *
 * What a mode changes: the rail's entries (and so `Ctrl+1..9`), which routes can be opened at all,
 * the layout the shell draws (`data-cx-layout` on the root element), and the window size it asks
 * the host for.
 */
@Injectable({ providedIn: 'root' })
export class AppMode {
  /** The attribute the shell and the views switch the compact layout on. */
  static readonly LayoutAttribute = 'data-cx-layout';

  /** Where the last mode is kept for the first paint of the next start. */
  static readonly StorageKey = 'cx.app-mode';

  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly hostWindow = inject(HostWindow);
  private readonly settings = inject(AppSettings);
  private readonly started = findAppMode(inject(START_MODE));

  /** Whether this start's mode was named by the host, which then wins over the remembered one. */
  private pinned = this.started !== undefined;

  /** The mode in force. */
  readonly current = signal<AppModeName>(this.started?.id ?? this.remembered() ?? 'full');

  /** Its profile. */
  readonly profile = computed<AppModeProfile>(() => findAppMode(this.current()) ?? APP_MODES[0]);

  /** Whether the window is the single column of a compact mode. */
  readonly compact = computed(() => this.profile().windowLayout === 'compact');

  constructor() {
    const remember = computed(() => {
      const section = this.settings.settings()?.window;

      return section ? (section.rememberPlacement ?? true) : undefined;
    });

    effect(() => {
      const profile = this.profile();
      const known = remember();

      this.document.documentElement.setAttribute(AppMode.LayoutAttribute, profile.windowLayout);

      untracked(() =>
        this.hostWindow.setLayout({
          mode: profile.id,
          layout: profile.windowLayout,
          width: profile.windowSize.width,
          height: profile.windowSize.height,
          ...(known === undefined ? {} : { remember: known }),
        }),
      );
    });

    // The service may answer before the first view is there. The router was on its way to a view of the mode before then, and arrives
    // at one that this mode hides.
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.leaveHidden());

    // What the service remembers, at start and whenever another window changes it.
    effect(() => {
      const mode = this.settings.settings()?.window?.mode;

      if (mode) {
        untracked(() => this.adopt(mode));
      }
    });
  }

  /**
   * Whether the mode lets that address be opened.
   *
   * Only the views on the rail belong to a mode; anything else - the kit in a development build -
   * is not the mode's to forbid.
   */
  allows(url: string): boolean {
    const path = '/' + (url.split(/[?#]/)[0].split('/').find((segment) => segment.length > 0) ?? '');
    const onRail = RAIL_ITEMS.some((item) => item.path === path);

    return !onRail || this.profile().railItems.includes(path);
  }

  /**
   * Switches to a mode, because the user chose it.
   *
   * A compact mode opens at its own view: switching to Capture asks for the capture window, not
   * for whichever view happened to be open. Full keeps the open view, which every view is in.
   */
  async choose(name: AppModeName): Promise<void> {
    const profile = findAppMode(name);

    if (!profile) {
      return;
    }

    this.pinned = false;
    this.apply(profile.id);

    if (profile.windowLayout === 'compact' || !this.allows(this.router.url)) {
      void this.router.navigateByUrl(profile.startRoute);
    }

    try {
      await this.settings.save({ window: { mode: profile.id } });
    } catch {
      // The switch stands; the error surface has said that it was not saved.
    }
  }

  /** Takes the mode the service remembers, unless the host named this start's. */
  private adopt(name: string): void {
    const profile = findAppMode(name);

    if (this.pinned || !profile || profile.id === this.current()) {
      return;
    }

    this.apply(profile.id);
    this.leaveHidden();
  }

  /** Opens the mode's own view where the open one is not among its views. */
  private leaveHidden(): void {
    if (!this.allows(this.router.url)) {
      void this.router.navigateByUrl(this.profile().startRoute);
    }
  }

  private apply(name: AppModeName): void {
    this.current.set(name);

    try {
      this.document.defaultView?.localStorage.setItem(AppMode.StorageKey, name);
    } catch {
      // Without storage the next start waits for the service to say, as the very first one does.
    }
  }

  private remembered(): AppModeName | undefined {
    try {
      return findAppMode(this.document.defaultView?.localStorage.getItem(AppMode.StorageKey))?.id;
    } catch {
      return undefined;
    }
  }
}

/** A route of a rail entry matches only where the app mode shows that entry. */
export const inAppMode: CanMatchFn = (route) => inject(AppMode).allows('/' + (route.path ?? ''));

/** Where the application opens: the start route of the app mode. */
export const toModeStart: RedirectFunction = () => inject(AppMode).profile().startRoute;

/**
 * The routes, with the routes of the rail's entries guarded by the app mode.
 *
 * Applied where the router is provided rather than written into every route, so the route table
 * stays a list of views: a route the mode hides does not match, and the table's catch-all sends
 * the address to the mode's start.
 */
export function withAppModes(routes: Routes): Routes {
  return routes.map((route) =>
    RAIL_ITEMS.some((item) => item.path === '/' + route.path)
      ? { ...route, canMatch: [...(route.canMatch ?? []), inAppMode] }
      : route,
  );
}
