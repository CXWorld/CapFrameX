import { InjectionToken } from '@angular/core';

/** The desktops the interface has a look for. `unknown` gets the uniform one. */
export type DesktopKind = 'windows' | 'gnome' | 'kde' | 'unknown';

/** A window button, in the words every desktop uses for it. */
export type WindowButton = 'minimize' | 'maximize' | 'close';

/**
 * What the interface has to know about the desktop it runs on.
 *
 * This is the whole of the platform knowledge in the frontend (UI plan 6.3): the skin, the shell's
 * header and the window buttons follow from it, and no view ever asks.
 */
export interface DesktopInfo {
  /** Which desktop, as far as anybody could tell. */
  readonly desktop: DesktopKind;

  /**
   * Who draws the title bar.
   *
   * `custom` means the window has no frame and the page draws the bar, its drag region and the
   * window buttons. `system` means the desktop does - always in a browser tab, and by default
   * under KDE Plasma, where the title bar is KWin's.
   */
  readonly titleBar: 'custom' | 'system';

  /** The accent colour the user chose for the desktop, as `#rrggbb`, where there is one. */
  readonly accentColor: string | null;

  /** The window buttons the desktop shows, in its order. Only drawn with a custom title bar. */
  readonly windowButtons: readonly WindowButton[];

  /** The side they are on. */
  readonly windowButtonsSide: 'left' | 'right';
}

/**
 * The desktop as the host describes it, on `window.__CX__.desktop`.
 *
 * Every field is optional and a plain string, because it comes from outside the page: an unknown
 * desktop name or a malformed colour is ignored rather than trusted.
 */
export interface DesktopReport {
  readonly desktop?: string;
  readonly titleBar?: string;
  readonly accentColor?: string;
  readonly windowButtons?: readonly string[];
  readonly windowButtonsSide?: string;
}

/** What a page can find out by itself. */
export interface DesktopEnvironment {
  readonly userAgent: string;

  /** The query string of the page, with or without its question mark. */
  readonly search: string;
}

const DESKTOPS: readonly DesktopKind[] = ['windows', 'gnome', 'kde'];
const BUTTONS: readonly WindowButton[] = ['minimize', 'maximize', 'close'];

/**
 * Works out the desktop from the host's report, or failing that from what the page can see.
 *
 * Without a host there is little to see: a browser says "Windows" or "Linux", and on Linux it
 * cannot tell GNOME from Plasma. So Windows is recognised, and everything else is `unknown` unless
 * the address names a desktop - `?cx-desktop=gnome`, `?cx-titlebar=custom` - which is how a skin
 * is looked at during development and how a screenshot test asks for one.
 */
export function readDesktop(report: DesktopReport | undefined, environment: DesktopEnvironment): DesktopInfo {
  const query = new URLSearchParams(environment.search);
  const desktop = asDesktop(report?.desktop) ?? asDesktop(query.get('cx-desktop')) ?? guessDesktop(environment.userAgent);
  const titleBar = (report?.titleBar ?? query.get('cx-titlebar')) === 'custom' ? 'custom' : 'system';
  const buttons = (report?.windowButtons ?? []).filter((name): name is WindowButton =>
    BUTTONS.includes(name as WindowButton),
  );

  return {
    desktop,
    titleBar,
    accentColor: asColor(report?.accentColor ?? query.get('cx-accent')),
    // A desktop that names none still needs a way to close the window.
    windowButtons: buttons.length > 0 ? buttons : BUTTONS,
    windowButtonsSide: report?.windowButtonsSide === 'left' ? 'left' : 'right',
  };
}

function asDesktop(name: string | null | undefined): DesktopKind | null {
  const known = DESKTOPS.find((desktop) => desktop === name?.toLowerCase());

  return known ?? null;
}

function guessDesktop(userAgent: string): DesktopKind {
  return /\bWindows\b/i.test(userAgent) ? 'windows' : 'unknown';
}

/** `#rrggbb`, or `rrggbb` as an address carries it. Anything else is no colour. */
function asColor(value: string | null | undefined): string | null {
  const match = /^#?([0-9a-f]{6})$/i.exec(value?.trim() ?? '');

  return match ? `#${match[1].toLowerCase()}` : null;
}

/** The desktop this window runs on. */
export const DESKTOP = new InjectionToken<DesktopInfo>('CapFrameX desktop', {
  providedIn: 'root',
  factory: () =>
    readDesktop(globalThis.window?.__CX__?.desktop, {
      userAgent: globalThis.navigator?.userAgent ?? '',
      search: globalThis.location?.search ?? '',
    }),
});
