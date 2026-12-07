import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

import { Icon } from '../../ui/icon/icon';
import { Logo } from '../../ui/logo/logo';
import { Skin } from '../host/skin';
import { RAIL_ITEMS } from './rail-items';

/**
 * The navigation rail.
 *
 * An icon over a short label for each view: nine destinations are too many to learn from icons
 * alone, and a labelled rail is what both Windows applications and the Linux desktops show. The
 * list is ordered once in `RAIL_ITEMS` and rendered in two groups, because Settings belongs at the
 * bottom and is not a view like the others.
 *
 * How the open view is marked is the skin's: an accent line beside a tinted button in the uniform
 * look and on Windows, a neutral fill on GNOME, the accent-tinted outline of a Breeze selection on
 * Plasma. On GNOME, which has no title bar, the logo sits at the top of the rail.
 */
@Component({
  selector: 'cx-rail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Logo, RouterLink, RouterLinkActive],
  host: { class: 'cx-rail' },
  template: `
    @if (skin.name() === 'gnome') {
      <span class="logo"><cx-logo [size]="24" /></span>
    }

    <nav aria-label="Views">
      @for (item of leading; track item.path) {
        <a [routerLink]="item.path" routerLinkActive="active" [attr.aria-label]="item.label" [title]="item.label">
          <cx-icon [name]="item.icon" [size]="20" />
          <span aria-hidden="true">{{ item.short ?? item.label }}</span>
        </a>
      }
    </nav>

    <div class="spacer"></div>

    <nav aria-label="Application">
      @for (item of trailing; track item.path) {
        <a [routerLink]="item.path" routerLinkActive="active" [attr.aria-label]="item.label" [title]="item.label">
          <cx-icon [name]="item.icon" [size]="20" />
          <span aria-hidden="true">{{ item.short ?? item.label }}</span>
        </a>
      }
    </nav>
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-1);
      width: var(--cx-rail-width);
      padding: var(--cx-space-3) 0;
      border-right: 1px solid var(--cx-line);
      background: var(--cx-rail-bg);
    }

    /* Where a pane has a header of its own, the rail's is the logo. */
    .logo {
      display: grid;
      flex: none;
      place-items: center;
      height: var(--cx-pane-header);
      margin-top: calc(-1 * var(--cx-space-3));
    }

    nav {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-1);
    }

    a {
      position: relative;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 3px;
      width: calc(var(--cx-rail-width) - 8px);
      height: var(--cx-rail-button);
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-10);
      font-weight: var(--cx-weight-medium);
      text-decoration: none;
    }

    a:hover {
      background: var(--cx-hover);
      color: var(--cx-text);
    }

    a.active {
      border-color: var(--cx-rail-select-border);
      background: var(--cx-select-bg);
      color: var(--cx-select-text);
    }

    /* The accent line beside the open view, where the skin has one. */
    a.active::before {
      position: absolute;
      top: 13px;
      bottom: 13px;
      left: -5px;
      display: var(--cx-rail-indicator);
      width: 3px;
      border-radius: 2px;
      background: var(--cx-text-accent);
      content: '';
    }

    .spacer {
      flex: 1;
    }
  `,
})
export class Rail {
  protected readonly skin = inject(Skin);
  protected readonly leading = RAIL_ITEMS.filter((item) => !item.trailing);
  protected readonly trailing = RAIL_ITEMS.filter((item) => item.trailing);
}
