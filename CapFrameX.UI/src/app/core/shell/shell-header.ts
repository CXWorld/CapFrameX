import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { Logo } from '../../ui/logo/logo';
import { Skin } from '../host/skin';
import { ServiceStatus } from '../service/service-status';
import { AppMode } from './app-mode';
import { ModeSwitch } from './mode-switch';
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
 * The window buttons sit at the end the desktop keeps them at. On GNOME with the buttons on the
 * left, libadwaita would put them into the header of the sidebar; here that header is the list's,
 * which belongs to the view, so they start the workspace pane's header instead - as they do in a
 * window without a sidebar.
 *
 * In the compact layout of an app mode the header is the window's only chrome, as
 * `capture-compact.html` draws it: no search, a button back to the full application, and a main
 * menu that holds the mode's views and the modes. On GNOME the view's name is the header bar's
 * title, between them.
 *
 * Only what works is drawn. The capture button of the mockups comes with its work package; the
 * mode switch of the full window sits at the foot of the rail.
 */
@Component({
  selector: 'cx-shell-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Logo, ModeSwitch, NgTemplateOutlet, WindowButtons],
  host: {
    '[class]': 'skin.name()',
    '[class.drags]': 'skin.drawsTitleBar()',
    '[class.compact]': 'mode.compact()',
  },
  template: `
    <div class="lead">
      @if (buttonsAtStart()) {
        <cx-window-buttons side="start" />
      }

      @if (mode.compact() && (skin.name() === 'gnome' || skin.name() === 'kde')) {
        <ng-container [ngTemplateOutlet]="fullButton" />
      } @else if (skin.name() !== 'gnome') {
        <cx-logo [size]="skin.name() === 'kde' ? 18 : 24" />
        <p class="names">
          <b>CapFrameX</b>
          <span>{{ title.view() }}</span>
        </p>
      }
    </div>

    @if (mode.compact()) {
      @if (skin.name() === 'gnome') {
        <b class="title">{{ title.view() }}</b>
      } @else {
        <span></span>
      }
    } @else if (skin.name() === 'kde') {
      <span></span>
    } @else {
      <ng-container [ngTemplateOutlet]="searchButton" />
    }

    <div class="trail">
      @if (mode.compact()) {
        @if (skin.name() !== 'gnome' && skin.name() !== 'kde') {
          <ng-container [ngTemplateOutlet]="fullButton" />
        }
        @defer (on immediate) {
          <cx-mode-switch variant="menu" />
        } @placeholder {
          <span class="menu-slot"></span>
        }
      } @else {
        @if (skin.name() === 'kde') {
          <ng-container [ngTemplateOutlet]="searchButton" />
        }

        @if (skin.name() === 'gnome') {
          <span class="state" [class.online]="status.online()" role="status">
            <span class="dot" aria-hidden="true"></span>
            {{ status.description() }}
          </span>
        }
      }

      @if (skin.drawsTitleBar() && !buttonsAtStart()) {
        <cx-window-buttons side="end" />
      }
    </div>

    <ng-template #searchButton>
      <button type="button" class="search" (click)="search.ask()">
        <cx-icon name="search" [size]="14" />
        <span>Search captures</span>
        <kbd>Ctrl K</kbd>
      </button>
    </ng-template>

    <!-- A compact window's way back: Plasma's toolbar says it in words, the others with an icon. -->
    <ng-template #fullButton>
      @if (skin.name() === 'kde') {
        <button type="button" class="cx-button ghost full" title="Switch to the full application" (click)="toFull()">
          <cx-icon name="layout-sidebar" [size]="16" />
          Full mode
        </button>
      } @else {
        <button
          type="button"
          class="cx-icon-button full"
          aria-label="Switch to the full application"
          title="Switch to the full application"
          (click)="toFull()"
        >
          <cx-icon name="layout-sidebar" [size]="16" />
        </button>
      }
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
      align-self: stretch;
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

    /* Where the field is narrower than its words, they end in an ellipsis before the key. */
    .search span {
      overflow: hidden;
      min-width: 0;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .search cx-icon,
    .search kbd {
      flex: none;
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

      /*
       * This header is only as wide as the workspace, and its end holds the state of the service
       * beside the window buttons. Neither side gives way below what it holds: the search between
       * them is centred while there is room and narrower where there is not - a narrow window, a
       * wide list - instead of lying under the state.
       */
      grid-template-columns: minmax(max-content, 1fr) minmax(0, auto) minmax(max-content, 1fr);
    }

    :host(.gnome) .search {
      width: min(360px, 34vw);
      max-width: 100%;
      height: var(--cx-field-height);
    }

    /* A compact window: the logo in a narrower cell, nothing between the names and the buttons. */
    :host(.compact) cx-logo {
      width: 44px;
    }

    :host(.compact) .trail {
      gap: var(--cx-space-1);
      padding-left: var(--cx-space-2);
    }

    :host(.compact:not(.drags)) .trail {
      padding-right: var(--cx-space-3);
    }

    :host(.kde.compact) .lead {
      padding-left: var(--cx-space-3);
    }

    :host(.gnome.compact) .lead {
      padding-left: var(--cx-space-1);
    }

    /* Where the main menu appears a moment after the first paint, with the CDK it needs. */
    .menu-slot {
      width: 28px;
    }

    :host(.gnome) .menu-slot {
      width: 34px;
    }

    .title {
      font-size: var(--cx-text-13);
      font-weight: 700;
      white-space: nowrap;
    }

    /* libadwaita's header bar buttons are larger and rounder than a toolbar's. */
    :host(.gnome) .cx-icon-button {
      width: 34px;
      height: 34px;
      border-radius: 9px;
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
  protected readonly mode = inject(AppMode);

  /**
   * Whether the window buttons go at the start of the header: where the page draws the frame and
   * the desktop keeps them on the left (GNOME's `gtk-decoration-layout`, Plasma's title bar
   * buttons), as the host reports it.
   */
  protected readonly buttonsAtStart = computed(
    () => this.skin.drawsTitleBar() && this.skin.desktop.windowButtonsSide === 'left',
  );

  protected toFull(): void {
    void this.mode.choose('full');
  }
}
