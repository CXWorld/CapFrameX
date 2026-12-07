import { DOCUMENT, Injectable, computed, effect, inject, signal } from '@angular/core';

import { DESKTOP, DesktopKind } from './desktop';

/** A look. `cx` is the uniform one, the same on every platform. */
export type SkinName = 'cx' | 'windows' | 'gnome' | 'kde';

/** The look a desktop gets when the interface adapts to it. */
export function skinFor(desktop: DesktopKind): SkinName {
  return desktop === 'unknown' ? 'cx' : desktop;
}

/**
 * Which look is in force.
 *
 * The interface adapts to the desktop unless the user turned that off (decision D11 of the UI
 * plan). The stylesheets in `styles/skins/` answer for everything drawn in CSS; the shell reads
 * `name()` for the three things that differ in structure - the header, the place of the global
 * state and the window buttons - and the chart reads it because canvas has to be told.
 */
@Injectable({ providedIn: 'root' })
export class Skin {
  /** The attribute the stylesheets switch on. */
  static readonly Attribute = 'data-cx-skin';

  /** Where the last answer about adapting is kept, so the next start does not begin with the wrong look. */
  static readonly StorageKey = 'cx.adapt-to-desktop';

  private readonly document = inject(DOCUMENT);

  /** The desktop this window runs on. */
  readonly desktop = inject(DESKTOP);

  /** Whether the interface follows the desktop. The setting is the service's; this is what it last said. */
  readonly adapt = signal(this.remembered());

  /** The look in force. */
  readonly name = computed<SkinName>(() => (this.adapt() ? skinFor(this.desktop.desktop) : 'cx'));

  /** Whether the page draws the window's title bar and buttons. */
  readonly drawsTitleBar = computed(() => this.desktop.titleBar === 'custom');

  constructor() {
    effect(() => {
      const root = this.document.documentElement;
      const name = this.name();

      root.setAttribute(Skin.Attribute, name);

      // Only the two skins that derive their accent tints from `--cx-accent` take the desktop's.
      // The uniform look and Windows keep CapFrameX's blue: their tints are fixed values.
      const accent = name === 'gnome' || name === 'kde' ? this.desktop.accentColor : null;

      if (accent) {
        root.style.setProperty('--cx-accent', accent);
      } else {
        root.style.removeProperty('--cx-accent');
      }
    });
  }

  /** Records whether the interface follows the desktop. */
  setAdapt(adapt: boolean): void {
    this.adapt.set(adapt);

    try {
      this.document.defaultView?.localStorage.setItem(Skin.StorageKey, String(adapt));
    } catch {
      // A page without storage starts adapted next time, which is the default anyway.
    }
  }

  private remembered(): boolean {
    try {
      return this.document.defaultView?.localStorage.getItem(Skin.StorageKey) !== 'false';
    } catch {
      return true;
    }
  }
}
