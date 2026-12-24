import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

import { HostFiles } from '../../core/host/host-files';
import { Icon } from '../../ui/icon/icon';
import { SearchField } from '../../ui/search-field/search-field';
import { SETTINGS_PAGES, pageMatches } from './settings-pages';
import { SettingsStore } from './settings-store';

/**
 * The context list of the settings: the categories, a search over them, and where the
 * configuration is kept.
 *
 * Built like the record library beside the other views - the same pane, heading and search field -
 * so that on GNOME its heading is the pane's header bar there as well. The search finds a page by
 * the names of the settings on it, not only by its own.
 */
@Component({
  selector: 'cx-settings-categories',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, RouterLink, RouterLinkActive, SearchField],
  template: `
    <header>
      <h2>Settings</h2>
    </header>

    <cx-search-field [(value)]="query" placeholder="Search settings" />

    <nav aria-label="Settings categories">
      @for (page of shown(); track page.id) {
        <a [routerLink]="['/settings', page.id]" routerLinkActive="active" ariaCurrentWhenActive="page">
          <cx-icon [name]="page.icon" [size]="16" />
          <span>{{ page.label }}</span>
        </a>
      } @empty {
        <p class="note">No setting is called “{{ query() }}”.</p>
      }
    </nav>

    <footer>
      @if (store.paths(); as paths) {
        <span class="folder" [attr.title]="paths.configurationDirectory">{{ paths.configurationDirectory }}</span>
        @if (files.available) {
          <button type="button" class="cx-link" (click)="files.open('configuration')">Open folder</button>
        }
      }
    </footer>
  `,
  styles: `
    :host {
      position: relative;
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-3);
      width: var(--cx-list-width);
      padding: var(--cx-list-top) var(--cx-space-4) 0;
      border-right: 1px solid var(--cx-line);
      background: var(--cx-bg-panel);
      overflow: hidden;
    }

    header {
      display: flex;
      flex: none;
      align-items: center;
      height: var(--cx-list-header);
      padding-left: var(--cx-space-2);
    }

    h2 {
      font-size: var(--cx-text-13);
      font-weight: var(--cx-heading-weight);
    }

    nav {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-1);
      min-height: 0;
      margin-top: var(--cx-space-1);
      overflow-y: auto;
    }

    a {
      display: grid;
      grid-template-columns: 18px minmax(0, 1fr);
      align-items: center;
      gap: var(--cx-space-4);
      padding: var(--cx-space-3) var(--cx-space-4);
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-medium);
      text-decoration: none;
    }

    a cx-icon {
      color: var(--cx-text-faint);
    }

    a:hover {
      background: var(--cx-hover);
    }

    a.active {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    a.active cx-icon {
      color: var(--cx-text-accent);
    }

    .note {
      padding: var(--cx-space-2) var(--cx-space-2) 0;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    footer {
      display: flex;
      flex: none;
      gap: var(--cx-space-3);
      min-height: 33px;
      margin: 0 calc(-1 * var(--cx-space-4));
      padding: var(--cx-space-3) var(--cx-space-7) 9px;
      border-top: 1px solid var(--cx-line);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.4;
    }

    .folder {
      flex: 1;
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      user-select: text;
    }
  `,
})
export class SettingsCategories {
  protected readonly store = inject(SettingsStore);
  protected readonly files = inject(HostFiles);
  protected readonly query = signal('');
  protected readonly shown = computed(() => SETTINGS_PAGES.filter((page) => pageMatches(page, this.query())));
}
