import { InjectionToken } from '@angular/core';

import { CxHostGlobals } from '../config/runtime-config';

/**
 * The app mode the host asks this window to start in, as it named it.
 *
 * The host passes its start parameter (`--mode=capture` from a shortcut or the autostart, UI plan
 * 4a) on as `window.__CX__.mode`, beside the desktop. Without a host - a browser tab during
 * development, a browser test - `?cx-mode=capture` names one, as `?cx-desktop=` names a desktop.
 *
 * Only read here, not trusted: which modes exist is the shell's to know, and a name it does not
 * know is ignored there. Lower-cased and trimmed, because a command line is typed by hand.
 */
export function readStartMode(globals: CxHostGlobals | undefined, search: string): string | null {
  const named = globals?.mode ?? new URLSearchParams(search).get('cx-mode');
  const mode = named?.trim().toLowerCase();

  return mode ? mode : null;
}

/** The mode this window was started in, if the host or the address named one. */
export const START_MODE = new InjectionToken<string | null>('CapFrameX start mode', {
  providedIn: 'root',
  factory: () => readStartMode(globalThis.window?.__CX__, globalThis.location?.search ?? ''),
});
