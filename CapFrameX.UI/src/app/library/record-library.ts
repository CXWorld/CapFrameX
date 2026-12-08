import { CdkVirtualForOf, CdkVirtualScrollViewport } from '@angular/cdk/scrolling';
import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked, viewChild } from '@angular/core';

import { SearchRequest } from '../core/shell/search-request';
import { RecordCard } from '../ui/record-card/record-card';
import { SearchField } from '../ui/search-field/search-field';
import { RecordLibraryStore } from './record-library-store';
import { LibraryRow, RECORD_GAP, RECORD_ROW_HEIGHT, buildRows, rowHeight } from './record-rows';
import { RowHeights } from './row-heights';

/** How close to the end of what is loaded, in rows, the next page is asked for. */
const LOOKAHEAD_ROWS = 40;

/**
 * The context list of the analysis view: every capture the service knows.
 *
 * Its heading row is the top of its pane. Where a pane has a header bar of its own (GNOME) the row
 * is that bar, as tall as the workspace's beside it; elsewhere it is an ordinary heading under the
 * window's title bar. The list tokens say which.
 *
 * The list is virtual: only the rows in view and a margin around them are in the page, so five
 * thousand captures cost what twenty do. Every row has a known height for that (`record-rows.ts`),
 * which is why a card's height is fixed rather than whatever its text needs.
 */
@Component({
  selector: 'cx-record-library',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkVirtualForOf, CdkVirtualScrollViewport, RecordCard, RowHeights, SearchField],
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
      <cdk-virtual-scroll-viewport class="records" role="listbox" aria-label="Captures" [cxRowHeights]="heights()">
        <div *cdkVirtualFor="let row of rows(); trackBy: trackRow" class="row" [style.height.px]="rowHeight(row)">
          @if (row.kind === 'record') {
            <cx-record-card
              [record]="row.record"
              [selected]="row.record.id === store.selectedId()"
              [style.height.px]="cardHeight"
              tabindex="0"
              (click)="store.select(row.record.id)"
              (keydown.enter)="store.select(row.record.id)"
              (keydown.space)="store.select(row.record.id)"
            />
          } @else {
            <p class="more">Loading more…</p>
          }
        </div>
      </cdk-virtual-scroll-viewport>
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

    /* The viewport reaches the edges of the pane, so its scrollbar sits at the pane's border rather
       than beside the cards; the cards keep the pane's padding inside it. */
    .records {
      flex: 1;
      min-height: 0;
      margin: 0 calc(-1 * var(--cx-space-4));
      scrollbar-width: thin;
    }

    .records ::ng-deep .cdk-virtual-scroll-content-wrapper {
      right: 0;
      left: 0;
      min-width: 0;
      padding: 0 var(--cx-space-4);
    }

    .row {
      display: flex;
      flex-direction: column;
      justify-content: flex-start;
    }

    .more {
      padding: var(--cx-space-3) var(--cx-space-2) 0;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }
  `,
})
export class RecordLibrary {
  protected readonly store = inject(RecordLibraryStore);

  private readonly request = inject(SearchRequest);
  private readonly field = viewChild(SearchField);
  private readonly viewport = viewChild(CdkVirtualScrollViewport);

  /** The requests there were when this list appeared; only a later one is meant for it. */
  private seen = this.request.count();

  /** A card fills its row but the gap below it. */
  protected readonly cardHeight = RECORD_ROW_HEIGHT - RECORD_GAP;

  protected readonly rows = computed(() => buildRows(this.store.records(), this.store.complete()));
  protected readonly heights = computed(() => this.rows().map(rowHeight));
  protected readonly rowHeight = rowHeight;

  protected readonly trackRow = (_: number, row: LibraryRow) => row.key;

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

    // The next page is asked for while the user is still some way from the end of this one.
    effect((onCleanup) => {
      const viewport = this.viewport();

      if (!viewport) {
        return;
      }

      const watching = viewport.renderedRangeStream.subscribe((range) => this.approach(range.end));

      onCleanup(() => watching.unsubscribe());
    });

    // A page that arrived may still leave the end in view, and then nothing scrolls to ask again.
    effect(() => {
      this.rows();

      untracked(() => {
        const viewport = this.viewport();

        if (viewport) {
          this.approach(viewport.getRenderedRange().end);
        }
      });
    });
  }

  private approach(renderedEnd: number): void {
    if (renderedEnd >= this.rows().length - LOOKAHEAD_ROWS) {
      this.store.loadMore();
    }
  }
}
