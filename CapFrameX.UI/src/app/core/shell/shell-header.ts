import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { Logo } from '../../ui/logo/logo';
import { Skin } from '../host/skin';
import { ServiceStatus } from '../service/service-status';
import { SearchRequest } from './search-request';
import { WindowButtons } from './window-buttons';
import { WindowTitle } from './window-title';

/**
 * The shell's header, which is where the looks differ in structure (UI plan 6.3, D11).
 *
 *  - Uniform look and Windows: a title bar across the window - logo, the open view, the search -
 *    and the window buttons where the page draws the frame.
 *  - KDE Plasma: the title bar is KWin's, so this is a toolbar below it. The search sits at its
 *    end, where Plasma applications keep theirs.
 *  - GNOME: no bar across the window. Every pane has a header of its own; this one lies over the
 *    workspace (the shell says where it starts), the logo moves to the rail and the list brings
 *    its own. With no status bar on GNOME, the state of the service is a pill here.
 *
 * Only what works is drawn. The app mode switch and the capture button of the mockups come with
 * their work packages.
 */
@Component({
  selector: 'cx-shell-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Logo, NgTemplateOutlet, WindowButtons],
  host: {
    '[class]': 'skin.name()',
    '[class.drags]': 'skin.drawsTitleBar()',
  },
  template: `
    <div class="lead">
      @if (skin.name() !== 'gnome') {
        <cx-logo [size]="skin.name() === 'kde' ? 18 : 24" />
        <p class="names">
          <b>CapFrameX</b>
          <span>{{ title.view() }}</span>
        </p>
      }
    </div>

    @if (skin.name() === 'kde') {
      <span></span>
    } @else {
      <ng-container [ngTemplateOutlet]="searchButton" />
    }

    <div class="trail">
      @if (skin.name() === 'kde') {
        <ng-container [ngTemplateOutlet]="searchButton" />
      }

      @if (skin.name() === 'gnome') {
        <span class="state" [class.online]="status.online()" role="status">
          <span class="dot" aria-hidden="true"></span>
          {{ status.description() }}
        </span>
      }

      @if (skin.drawsTitleBar()) {
        <cx-window-buttons />
      }
    </div>

    <ng-template #searchButton>
      <button type="button" class="search" (click)="search.ask()">
        <cx-icon name="search" [size]="14" />
        <span>Search captures</span>
        <kbd>Ctrl K</kbd>
      </button>
    </ng-template>
  `,
  styles: `
    :host {
      display: grid;
      flex: none;
      grid-template-columns: minmax(0, 1fr) auto minmax(0, 1fr);
      align-items: center;
      gap: var(--cx-space-3);
      height: var(--cx-header-height);
      border-bottom: 1px solid var(--cx-line);
      background: var(--cx-bg-chrome);
      user-select: none;
    }

    /* A frameless window is moved by its title bar; everything one can press is exempt. */
    :host(.drags) {
      -webkit-app-region: drag;
    }

    :host(.drags) button {
      -webkit-app-region: no-drag;
    }

    .lead {
      display: flex;
      align-items: center;
      min-width: 0;
    }

    cx-logo {
      flex: none;
      justify-content: center;
      width: var(--cx-rail-width);
    }

    .names {
      display: flex;
      align-items: baseline;
      gap: var(--cx-space-3);
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
      white-space: nowrap;
    }

    .names b {
      color: var(--cx-text);
      font-size: 12.5px;
      font-weight: var(--cx-weight-semibold);
    }

    .search {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      width: min(400px, 40vw);
      height: 28px;
      padding: 0 var(--cx-space-2) 0 var(--cx-space-4);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
      cursor: pointer;
    }

    .search:hover {
      color: var(--cx-text-muted);
    }

    .search kbd {
      margin-left: auto;
    }

    .trail {
      display: flex;
      align-items: center;
      align-self: stretch;
      justify-self: end;
      gap: var(--cx-space-2);
    }

    /* KDE Plasma: a toolbar under the title bar KWin draws. */
    :host(.kde) {
      border-bottom-color: var(--cx-line-strong);
    }

    :host(.kde) cx-logo {
      width: auto;
      padding: 0 var(--cx-space-3) 0 var(--cx-space-5);
    }

    :host(.kde) .search {
      width: 300px;
      margin-right: var(--cx-space-3);
    }

    /* GNOME: the header of the workspace pane. The shell sets where that pane starts. */
    :host(.gnome) {
      position: absolute;
      z-index: 1;
      top: 0;
      right: 0;
      left: var(--cx-header-left, 0);
      height: var(--cx-pane-header);
      padding-left: var(--cx-space-3);
      border-bottom: 0;
      background: var(--cx-bg);
    }

    :host(.gnome) .search {
      width: min(360px, 34vw);
      height: var(--cx-field-height);
    }

    .state {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      height: 28px;
      margin-right: var(--cx-space-3);
      padding: 0 11px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
      font-size: var(--cx-text-12);
      font-weight: 700;
      white-space: nowrap;
    }

    .dot {
      width: 7px;
      height: 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-text-faint);
    }

    .state.online .dot {
      background: var(--cx-good);
    }
  `,
})
export class ShellHeader {
  protected readonly skin = inject(Skin);
  protected readonly title = inject(WindowTitle);
  protected readonly status = inject(ServiceStatus);
  protected readonly search = inject(SearchRequest);
}
