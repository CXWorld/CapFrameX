import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';

import { AppMode } from '../../core/shell/app-mode';
import { Workspace } from '../../ui/workspace/workspace';
import { SettingsCategories } from './settings-categories';
import { SETTINGS_PAGES } from './settings-pages';

/**
 * Settings: the categories as the context list, a page per category in the workspace (the
 * mockup's Settings view).
 *
 * Every value is the service's: a change is sent, validated as a whole and answered with what the
 * settings now are. Nothing is kept locally and reconciled afterwards, so a page cannot show
 * something the service rejected.
 *
 * A compact window of an app mode has no room for the list; the category is then a choice at the
 * top of the page.
 */
@Component({
  selector: 'cx-settings-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, SettingsCategories, Workspace],
  template: `
    @if (!mode.compact()) {
      <cx-settings-categories />
    }

    <cx-workspace>
      @if (mode.compact()) {
        <select aria-label="Settings category" [value]="page()" (change)="open($any($event.target).value)">
          @for (category of pages; track category.id) {
            <option [value]="category.id" [selected]="category.id === page()">{{ category.label }}</option>
          }
        </select>
      }

      <router-outlet />
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    select {
      flex: none;
      align-self: flex-start;
      min-width: 180px;
    }
  `,
})
export class SettingsView {
  protected readonly mode = inject(AppMode);
  protected readonly pages = SETTINGS_PAGES;

  private readonly router = inject(Router);

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  /** The category open now. */
  protected readonly page = computed(() => this.url().split(/[?#]/)[0].split('/')[2] ?? SETTINGS_PAGES[0].id);

  protected open(page: string): void {
    void this.router.navigate(['/settings', page]);
  }
}
