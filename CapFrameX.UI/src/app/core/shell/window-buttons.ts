import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { WindowButton } from '../host/desktop';
import { HostWindow } from '../host/host-window';
import { Skin } from '../host/skin';

/** The glyph of one button, as a path on a 10 by 10 grid. */
interface Glyph {
  readonly path: string;
  readonly stroke: number;
}

/**
 * How each desktop draws its window buttons.
 *
 * Windows 11 draws hairline glyphs on wide flat buttons, libadwaita small glyphs on round
 * buttons, Breeze chevrons for minimise and maximise. A desktop without a set gets Windows',
 * which is the least particular.
 */
const GLYPHS: Record<'windows' | 'gnome' | 'kde', Record<WindowButton, Glyph>> = {
  windows: {
    minimize: { path: 'M0 5.5h10', stroke: 1 },
    maximize: { path: 'M.5 .5h9v9h-9z', stroke: 1 },
    close: { path: 'M0 0l10 10M10 0L0 10', stroke: 1 },
  },
  gnome: {
    minimize: { path: 'M2 7.5h6', stroke: 1.4 },
    maximize: { path: 'M2.2 2.2h5.6v5.6H2.2z', stroke: 1.4 },
    close: { path: 'M2.2 2.2l5.6 5.6M7.8 2.2L2.2 7.8', stroke: 1.4 },
  },
  kde: {
    minimize: { path: 'M1.5 3.5L5 7l3.5-3.5', stroke: 1.3 },
    maximize: { path: 'M1.5 6.5L5 3l3.5 3.5', stroke: 1.3 },
    close: { path: 'M1.5 1.5l7 7M8.5 1.5l-7 7', stroke: 1.3 },
  },
};

const LABELS: Record<WindowButton, string> = {
  minimize: 'Minimize',
  maximize: 'Maximize',
  close: 'Close',
};

/**
 * The window buttons, for a window whose title bar the page draws.
 *
 * They are the desktop's buttons in the desktop's order and on its side - the host reports all
 * three - so a frameless window still closes where its user's other windows close. Which look they take follows the
 * desktop, not the skin: with "adapt to the desktop" off the interface is uniform, the window it
 * sits in is not.
 */
@Component({
  selector: 'cx-window-buttons',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[class]': 'look() + " " + side()',
  },
  template: `
    @for (button of buttons(); track button.name) {
      <button
        type="button"
        [class]="button.name"
        [attr.aria-label]="button.label"
        [attr.title]="button.label"
        (click)="press(button.name)"
      >
        <svg
          width="10"
          height="10"
          viewBox="0 0 10 10"
          fill="none"
          stroke="currentColor"
          stroke-linecap="round"
          stroke-linejoin="round"
          [attr.stroke-width]="button.glyph.stroke"
          aria-hidden="true"
        >
          <path [attr.d]="button.glyph.path" />
        </svg>
      </button>
    }
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      align-self: stretch;

      /* The buttons are the one part of a title bar that must not drag the window. */
      -webkit-app-region: no-drag;
    }

    button {
      display: grid;
      place-items: center;
      padding: 0;
      border: 0;
      background: transparent;
      color: var(--cx-text);
      cursor: pointer;
    }

    svg {
      display: block;
    }

    :host(.windows) button {
      width: 46px;
      height: 100%;
    }

    :host(.windows) button:hover {
      background: var(--cx-hover-strong);
    }

    :host(.windows) button.close:hover {
      background: #c42b1c;
      color: #ffffff;
    }

    :host(.gnome) {
      gap: 12px;
      padding: 0 12px 0 6px;
    }

    /* At the start the room between the edge and the buttons is on the other side. */
    :host(.gnome.start) {
      padding: 0 6px 0 12px;
    }

    :host(.gnome) button {
      width: 24px;
      height: 24px;
      border-radius: 50%;
      background: var(--cx-hover-strong);
    }

    :host(.gnome) button:hover {
      background: var(--cx-line-strong);
    }

    :host(.kde) {
      gap: 4px;
      padding: 0 8px 0 4px;
    }

    :host(.kde.start) {
      padding: 0 4px 0 8px;
    }

    :host(.kde) button {
      width: 26px;
      height: 26px;
      border-radius: 50%;
    }

    :host(.kde) button:hover {
      background: var(--cx-hover-strong);
    }

    :host(.kde) button.close:hover {
      background: #da4453;
      color: #ffffff;
    }
  `,
})
export class WindowButtons {
  private readonly skin = inject(Skin);
  private readonly hostWindow = inject(HostWindow);

  /** Which end of the header they are at; only the room around them differs. */
  readonly side = input<'start' | 'end'>('end');

  /** Whose buttons these are. */
  protected readonly look = computed(() => {
    const desktop = this.skin.desktop.desktop;

    return desktop === 'unknown' ? 'windows' : desktop;
  });

  protected readonly buttons = computed(() =>
    this.skin.desktop.windowButtons.map((name) => ({
      name,
      label: LABELS[name],
      glyph: GLYPHS[this.look()][name],
    })),
  );

  protected press(button: WindowButton): void {
    switch (button) {
      case 'minimize':
        this.hostWindow.minimize();
        break;
      case 'maximize':
        this.hostWindow.toggleMaximize();
        break;
      case 'close':
        this.hostWindow.close();
        break;
    }
  }
}
