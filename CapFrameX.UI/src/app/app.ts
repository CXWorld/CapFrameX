import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRouteSnapshot, NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';

import { AppMode } from './core/shell/app-mode';
import { CONTEXT_LIST } from './core/shell/context-list';
import { ListSplitter } from './core/shell/list-splitter';
import { ListWidth } from './core/shell/list-width';
import { Rail } from './core/shell/rail';
import { RailState } from './core/shell/rail-state';
import { SearchRequest } from './core/shell/search-request';
import { ShellHeader } from './core/shell/shell-header';
import { StatusBar } from './core/shell/status-bar';
import { FileDrop } from './share/file-drop';

/**
 * The application shell: header, rail, workspace, status bar.
 *
 * The pattern every view follows is rail then context list then workspace, but only the header,
 * the rail and the status bar are the shell's. The middle column belongs to the view, because what
 * it lists - records, processes, sensor groups, overlay profiles - is the view's own idea.
 *
 * The one thing the shell has to know about that column is whether it is there: on GNOME the
 * header lies over the workspace pane alone, so it starts after the list where a view has one.
 *
 * Its right edge is the shell's too: the list's width can be dragged, and the shell sets it as
 * `--cx-list-width` for every view (`ListWidth`).
 *
 * The app mode decides the frame (UI plan 4a). A compact mode's window is one column: the header
 * and the view, no rail, and a status bar that keeps only the service's state and the mode - as
 * `capture-compact.html` draws it. The views see `data-cx-layout="compact"` on the root element
 * and leave their context list out.
 */
@Component({
  selector: 'cx-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FileDrop, ListSplitter, Rail, RouterOutlet, ShellHeader, StatusBar],
  host: {
    '[style.--cx-list-width.px]': 'listWidth.chosen()',
    '(document:keydown.control.k)': 'searchCaptures($event)',
    '(document:keydown)': 'openByShortcut($event)',
  },
  template: `
    <cx-shell-header [style.--cx-header-left]="headerLeft()" />
    <div class="frame">
      @if (!mode.compact()) {
        <cx-rail />
      }
      <main class="workspace" id="cx-workspace">
        <router-outlet />
      </main>
      @if (resizableList()) {
        <cx-list-splitter />
      }
    </div>
    <cx-status-bar />
    <cx-file-drop />
  `,
  styles: `
    :host {
      position: relative;
      display: flex;
      flex-direction: column;
      height: 100%;
    }

    .frame {
      position: relative;
      display: flex;
      flex: 1;
      min-height: 0;
    }

    .workspace {
      display: flex;
      flex: 1;
      min-width: 0;
    }
  `,
})
export class App {
  private readonly router = inject(Router);
  private readonly search = inject(SearchRequest);
  private readonly rail = inject(RailState);
  protected readonly mode = inject(AppMode);
  protected readonly listWidth = inject(ListWidth);

  private readonly hasContextList = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => chain(this.router.routerState.snapshot.root).some((route) => route.data[CONTEXT_LIST] === true)),
    ),
    { initialValue: false },
  );

  /** Whether the open view has a list whose edge can be dragged: never in a compact window. */
  protected readonly resizableList = computed(() => this.hasContextList() && !this.mode.compact());

  /** Where a header that belongs to the workspace pane starts. A compact window is one pane. */
  protected readonly headerLeft = computed(() => {
    if (this.mode.compact()) {
      return '0px';
    }

    return this.hasContextList() ? 'calc(var(--cx-rail-width) + var(--cx-list-width))' : 'var(--cx-rail-width)';
  });

  protected searchCaptures(event: Event): void {
    // The browser's own Ctrl+K puts the cursor in its address bar.
    event.preventDefault();
    this.search.ask();
  }

  /**
   * `Ctrl+1` to `Ctrl+9` open the rail's entries in order.
   *
   * By the key's place rather than its character: on an AZERTY keyboard the digits are shifted,
   * and the shortcut is the first key of the row either way. The keypad counts too.
   */
  protected openByShortcut(event: KeyboardEvent): void {
    const digit = /^(?:Digit|Numpad)([1-9])$/.exec(event.code)?.[1];

    if (!digit || !event.ctrlKey || event.altKey || event.shiftKey || event.metaKey) {
      return;
    }

    // In a browser tab the same keys switch tabs; the desktop window has no tabs to switch.
    event.preventDefault();
    this.rail.open(Number(digit));
  }
}

/**
 * The routes from the root to the open view. A view with pages of its own (Settings) says it has a
 * list on its own route, which its pages' routes do not inherit.
 */
function chain(route: ActivatedRouteSnapshot): ActivatedRouteSnapshot[] {
  return route.firstChild ? [route, ...chain(route.firstChild)] : [route];
}
