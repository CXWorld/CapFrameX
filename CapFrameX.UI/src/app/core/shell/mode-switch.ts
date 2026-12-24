import { CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ConnectedPosition } from '@angular/cdk/overlay';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { catchError, of, timeout } from 'rxjs';

import { Icon } from '../../ui/icon/icon';
import { HostWindow } from '../host/host-window';
import { silently } from '../http/silent';
import { AppMode } from './app-mode';
import { APP_MODES } from './app-modes';
import { RailState } from './rail-state';

/** The menu beside the rail, opening upwards from its foot. */
const BESIDE_THE_RAIL: ConnectedPosition[] = [
  { originX: 'end', originY: 'bottom', overlayX: 'start', overlayY: 'bottom', offsetX: 6 },
  { originX: 'end', originY: 'top', overlayX: 'start', overlayY: 'top', offsetX: 6 },
];

/** The menu under a header button, its right edge on the button's. */
const UNDER_THE_HEADER: ConnectedPosition[] = [
  { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
  { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 4 },
];

/**
 * Where the app mode is switched (UI plan 4a), as a menu.
 *
 *  - `rail`: the entry at the foot of the rail, which names the mode in force. Its own stop in the
 *    tab order rather than one of the rail's views: it opens a menu, and Enter, Space and the
 *    arrow keys do what they do on any menu button.
 *  - `menu`: the main menu of a compact window's header, which has no rail. It lists the mode's
 *    views as well - Settings would otherwise be out of reach but for a shortcut - then the modes.
 */
@Component({
  selector: 'cx-mode-switch',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger, Icon],
  host: { '[class]': 'variant()' },
  template: `
    @if (variant() === 'rail') {
      <button
        type="button"
        class="entry"
        [cdkMenuTriggerFor]="menu"
        [cdkMenuPosition]="besideTheRail"
        [attr.aria-label]="'App mode: ' + mode.profile().label"
        [attr.title]="'App mode: ' + mode.profile().label"
      >
        <cx-icon name="layout-sidebar" [size]="20" />
        <span aria-hidden="true">{{ mode.profile().label }}</span>
      </button>
    } @else {
      <button
        type="button"
        class="cx-icon-button"
        [cdkMenuTriggerFor]="menu"
        [cdkMenuPosition]="underTheHeader"
        aria-label="Main menu"
        title="Main menu"
      >
        <cx-icon name="menu-2" [size]="16" />
      </button>
    }

    <ng-template #menu>
      <div class="cx-menu" cdkMenu>
        @if (variant() === 'menu') {
          <div class="cx-menu-label">Views</div>
          @for (entry of rail.entries(); track entry.item.path) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItem
              [cdkMenuItemDisabled]="!entry.available"
              [attr.title]="entry.reason"
              (cdkMenuItemTriggered)="rail.open(entry.position)"
            >
              <cx-icon [name]="entry.item.icon" [size]="15" />
              {{ entry.item.label }}
            </button>
          }
          <hr class="cx-menu-separator" />
        }

        <div class="cx-menu-label">App mode</div>
        <div cdkMenuGroup>
          @for (profile of modes; track profile.id) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="profile.id === mode.current()"
              [attr.title]="profile.description"
              (cdkMenuItemTriggered)="choose(profile.id)"
            >
              <cx-icon [name]="profile.icon" [size]="15" />
              {{ profile.label }}
            </button>
          }
        </div>

        @if (window.present) {
          <hr class="cx-menu-separator" />
          <button type="button" class="cx-menu-item" cdkMenuItem [attr.title]="leaving" (cdkMenuItemTriggered)="exit()">
            <cx-icon name="power" [size]="15" />
            Exit CapFrameX
          </button>
        }
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: inline-flex;
    }

    /* Drawn as a rail entry, which is where it sits; it is a menu button all the same. */
    .entry {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 3px;
      width: calc(var(--cx-rail-width) - 8px);
      height: var(--cx-rail-button);
      padding: 0;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      background: transparent;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-10);
      font-weight: var(--cx-weight-medium);
      cursor: pointer;
    }

    .entry:hover,
    .entry[aria-expanded='true'] {
      background: var(--cx-hover);
      color: var(--cx-text);
    }
  `,
})
export class ModeSwitch {
  protected readonly mode = inject(AppMode);
  protected readonly rail = inject(RailState);
  protected readonly modes = APP_MODES;
  protected readonly besideTheRail = BESIDE_THE_RAIL;
  protected readonly underTheHeader = UNDER_THE_HEADER;

  protected readonly window = inject(HostWindow);
  private readonly http = inject(HttpClient);

  /** What "Exit" ends beside the window, which closing it does not. */
  protected readonly leaving = 'Ends the service as well: no hotkeys, no capture and no overlay until CapFrameX is started again.';

  /** Where it sits: at the foot of the rail, or as the main menu of a compact header. */
  readonly variant = input<'rail' | 'menu'>('rail');

  protected choose(id: (typeof APP_MODES)[number]['id']): void {
    void this.mode.choose(id);
  }

  /** The window goes either way: a service that does not answer is not there to be ended. */
  protected exit(): void {
    this.http
      .post('/api/app/shutdown', null, { context: silently() })
      .pipe(
        timeout(3000),
        catchError(() => of(null)),
      )
      .subscribe(() => this.window.close());
  }
}
