import { ChangeDetectionStrategy, Component, effect, inject, viewChild } from '@angular/core';

import { SearchRequest } from '../../core/shell/search-request';
import { RecordCard } from '../../ui/record-card/record-card';
import { SearchField } from '../../ui/search-field/search-field';
import { RecordLibraryStore } from './record-library-store';

/**
 * The context list of the analysis view: every capture the service knows.
 *
 * Its heading row is the top of its pane. Where a pane has a header bar of its own (GNOME) the row
 * is that bar, as tall as the workspace's beside it; elsewhere it is an ordinary heading under the
 * window's title bar. The list tokens say which.
 */
@Component({
  selector: 'cx-record-library',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RecordCard, SearchField],
  host: { class: 'cx-record-library' },
  template: `
    <header>
      <h2>
        Captures
        @if (!store.loading() && store.total() > 0) {
          <span class="count">{{ store.total() }}</span>
        }
      </h2>
    </header>

    <cx-search-field [(value)]="store.search" placeholder="Search captures" />

    @if (store.loading()) {
      <p class="note">Loading…</p>
    } @else if (store.records().length === 0) {
      <p class="note">
        @if (store.search()) {
          Nothing matches “{{ store.search() }}”.
        } @else {
          No captures yet. Import some from the settings view.
        }
      </p>
    } @else {
      <div class="records" role="listbox" aria-label="Captures">
        @for (record of store.records(); track record.id) {
          <cx-record-card
            [record]="record"
            [selected]="record.id === store.selectedId()"
            tabindex="0"
            (click)="store.select(record.id)"
            (keydown.enter)="store.select(record.id)"
            (keydown.space)="store.select(record.id)"
          />
        }
      </div>
    }
  `,
  styles: `
    :host {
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
      display: flex;
      align-items: center;
      gap: 7px;
      font-size: var(--cx-text-13);
      font-weight: var(--cx-heading-weight);
    }

    .count {
      padding: 1px 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
    }

    .note {
      padding: var(--cx-space-2) var(--cx-space-2) 0;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.5;
    }

    .records {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-1);
      padding-bottom: var(--cx-space-4);
      overflow-y: auto;
    }
  `,
})
export class RecordLibrary {
  protected readonly store = inject(RecordLibraryStore);

  private readonly request = inject(SearchRequest);
  private readonly field = viewChild(SearchField);

  /** The requests there were when this list appeared; only a later one is meant for it. */
  private seen = this.request.count();

  constructor() {
    // The header's search field and Ctrl+K ask for the keyboard from anywhere in the application.
    effect(() => {
      const count = this.request.count();
      const field = this.field();

      if (field && count !== this.seen) {
        this.seen = count;
        field.focus();
      }
    });
  }
}
