import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRouteSnapshot, NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';

import { CONTEXT_LIST } from './core/shell/context-list';
import { Rail } from './core/shell/rail';
import { SearchRequest } from './core/shell/search-request';
import { ShellHeader } from './core/shell/shell-header';
import { StatusBar } from './core/shell/status-bar';

/**
 * The application shell: header, rail, workspace, status bar.
 *
 * The pattern every view follows is rail then context list then workspace, but only the header,
 * the rail and the status bar are the shell's. The middle column belongs to the view, because what
 * it lists - records, processes, sensor groups, overlay profiles - is the view's own idea.
 *
 * The one thing the shell has to know about that column is whether it is there: on GNOME the
 * header lies over the workspace pane alone, so it starts after the list where a view has one.
 */
@Component({
  selector: 'cx-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Rail, RouterOutlet, ShellHeader, StatusBar],
  host: {
    '(document:keydown.control.k)': 'searchCaptures($event)',
  },
  template: `
    <cx-shell-header [style.--cx-header-left]="headerLeft()" />
    <div class="frame">
      <cx-rail />
      <main class="workspace">
        <router-outlet />
      </main>
    </div>
    <cx-status-bar />
  `,
  styles: `
    :host {
      position: relative;
      display: flex;
      flex-direction: column;
      height: 100%;
    }

    .frame {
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

  private readonly hasContextList = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => deepest(this.router.routerState.snapshot.root).data[CONTEXT_LIST] === true),
    ),
    { initialValue: false },
  );

  /** Where a header that belongs to the workspace pane starts. */
  protected readonly headerLeft = computed(() =>
    this.hasContextList() ? 'calc(var(--cx-rail-width) + var(--cx-list-width))' : 'var(--cx-rail-width)',
  );

  protected searchCaptures(event: Event): void {
    // The browser's own Ctrl+K puts the cursor in its address bar.
    event.preventDefault();
    this.search.ask();
  }
}

function deepest(route: ActivatedRouteSnapshot): ActivatedRouteSnapshot {
  return route.firstChild ? deepest(route.firstChild) : route;
}
