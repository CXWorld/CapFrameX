import { AppModeName } from '../../data-access/window-settings';
import { RAIL_ITEMS } from './rail-items';

/** A window layout: the three columns of the mockup, or the single column of a compact window. */
export type WindowLayout = 'full' | 'compact';

/**
 * An app mode: a reduced interface over the same application (UI plan 4a, issue 396).
 *
 * Nothing about a mode is a second code path. It says which rail entries exist, how the window is
 * laid out and where it opens; what a mode leaves out, nothing subscribes to, and the service's
 * on-demand policy does the saving.
 */
export interface AppModeProfile {
  readonly id: AppModeName;

  /** Its name, in the switcher, the settings and the status bar. */
  readonly label: string;

  /** What it is for, in a sentence. */
  readonly description: string;

  /** The icon in the sprite. */
  readonly icon: string;

  /** The routes of the rail entries it shows, in rail order. Every other view is out of reach. */
  readonly railItems: readonly string[];

  readonly windowLayout: WindowLayout;

  /** The window size it is designed for (CSS pixels); the host may restore the user's own. */
  readonly windowSize: { readonly width: number; readonly height: number };

  /** Where it opens. */
  readonly startRoute: string;
}

/**
 * The modes, in the order the switcher shows them.
 *
 * Settings is in every mode: a mode the user cannot leave without a keyboard shortcut is a trap.
 * The compact sizes are the mockup's (`capture-compact.html`, 420 by 640) and the plan's for the
 * Overlay window (480 by 640), whose mockup is still to be drawn.
 */
export const APP_MODES: readonly AppModeProfile[] = [
  {
    id: 'full',
    label: 'Full',
    description: 'Every view, in the three columns of the full window.',
    icon: 'layout-sidebar',
    railItems: RAIL_ITEMS.map((item) => item.path),
    windowLayout: 'full',
    windowSize: { width: 1280, height: 800 },
    startRoute: '/analysis',
  },
  {
    id: 'capture',
    label: 'Capture',
    description: 'A compact window for capturing, as FrameView and FRAPS have.',
    icon: 'camera',
    railItems: ['/capture', '/settings'],
    windowLayout: 'compact',
    windowSize: { width: 420, height: 640 },
    startRoute: '/capture',
  },
  {
    id: 'overlay',
    label: 'Overlay',
    description: 'A compact window for the in-game overlay and its sensors.',
    icon: 'eye',
    railItems: ['/overlay', '/sensor', '/settings'],
    windowLayout: 'compact',
    windowSize: { width: 480, height: 640 },
    startRoute: '/overlay',
  },
];

/** The profile of a mode by its name, or nothing for a name the shell does not know. */
export function findAppMode(name: string | null | undefined): AppModeProfile | undefined {
  return APP_MODES.find((mode) => mode.id === name);
}
