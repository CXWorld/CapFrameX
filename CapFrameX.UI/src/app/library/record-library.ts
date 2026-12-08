import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { CdkVirtualForOf, CdkVirtualScrollViewport } from '@angular/cdk/scrolling';
import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked, viewChild } from '@angular/core';

import { SearchRequest } from '../core/shell/search-request';
import { Icon } from '../ui/icon/icon';
import { RecordCard } from '../ui/record-card/record-card';
import { SearchField } from '../ui/search-field/search-field';
import { Segmented, SegmentedOption } from '../ui/segmented/segmented';
import { LIBRARY_SORTS, RecordLibraryStore } from './record-library-store';
import { LibraryGrouping, LibraryRow, RECORD_GAP, RECORD_ROW_HEIGHT, buildRows, rowHeight } from './record-rows';
import { RowHeights } from './row-heights';

/** How close to the end of what is loaded, in rows, the next page is asked for. */
const LOOKAHEAD_ROWS = 40;

/** The groupings the row under the search offers; the list without sections comes from an order. */
const GROUPINGS: readonly SegmentedOption[] = [
  { id: 'recent', label: 'Recent' },
  { id: 'game', label: 'Game' },
  { id: 'date', label: 'Date' },
];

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
 *
 * Above the list: the order and the game filter as menus in the heading, the search, and the
 * sections - recent, by game, by date - as a row of their own, as the mockup draws them.
 */
@Component({
  selector: 'cx-record-library',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CdkMenu,
    CdkMenuGroup,
    CdkMenuItemRadio,
    CdkMenuTrigger,
    CdkVirtualForOf,
    CdkVirtualScrollViewport,
    Icon,
    RecordCard,
    RowHeights,
    SearchField,
    Segmented,
  ],
  host: { class: 'cx-record-library' },
  template: `
    <header>
      <h2>
        Captures
        @if (!store.loading() && store.total() > 0) {
          <span class="count">{{ store.total() }}</span>
        }
      </h2>

      <button
        type="button"
        class="cx-icon-button"
        title="Sort"
        aria-label="Sort captures"
        [cdkMenuTriggerFor]="sortMenu"
      >
        <cx-icon name="arrows-sort" [size]="16" />
      </button>
      <button
        type="button"
        class="cx-icon-button"
        title="Filter by game"
        aria-label="Filter by game"
        [class.on]="store.game() !== null"
        [cdkMenuTriggerFor]="gameMenu"
        (cdkMenuOpened)="store.loadGames()"
      >
        <cx-icon name="filter" [size]="16" />
      </button>
    </header>

    <cx-search-field [(value)]="store.search" placeholder="Search captures" />

    <cx-segmented
      [stretch]="true"
      [options]="groupings"
      [selected]="store.grouping()"
      label="Group captures"
      (selectedChange)="group($event)"
    />

    @if (store.game(); as game) {
      <button
        type="button"
        class="filter"
        title="Show every game"
        [attr.aria-label]="'Show every game, not only ' + game"
        (click)="store.setGame(null)"
      >
        <span>{{ game }}</span>
        <cx-icon name="x" [size]="13" />
      </button>
    }

    @if (store.loading()) {
      <p class="note">Loading…</p>
    } @else if (store.records().length === 0) {
      <p class="note">
        @if (store.search()) {
          Nothing matches “{{ store.search() }}”.
        } @else if (store.game()) {
          No captures of {{ store.game() }}.
        } @else {
          No captures yet. Import some from the settings view.
        }
      </p>
    } @else {
      <cdk-virtual-scroll-viewport class="records" role="listbox" aria-label="Captures" [cxRowHeights]="heights()">
        <div
          *cdkVirtualFor="let row of rows(); trackBy: trackRow; templateCacheSize: 40"
          class="row"
          [style.height.px]="rowHeight(row)"
        >
          @if (row.kind === 'record') {
            <cx-record-card
              [record]="row.record"
              [when]="row.when"
              [titledBy]="row.titledBy"
              [selected]="row.record.id === store.selectedId()"
              [style.height.px]="cardHeight"
              tabindex="0"
              (click)="store.select(row.record.id)"
              (keydown.enter)="store.select(row.record.id)"
              (keydown.space)="store.select(row.record.id)"
            />
          } @else if (row.kind === 'section') {
            <p class="section">
              <span class="label">{{ row.label }}</span>
              @if (row.count !== null) {
                <span class="size">{{ row.count }}</span>
              }
            </p>
          } @else {
            <p class="more">Loading more…</p>
          }
        </div>
      </cdk-virtual-scroll-viewport>
    }

    <ng-template #sortMenu>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Sort by</div>
        <div cdkMenuGroup>
          @for (option of sorts; track option.sort) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="store.sort() === option.sort"
              (cdkMenuItemTriggered)="store.setSort(option.sort)"
            >
              {{ option.label }}
            </button>
          }
        </div>
      </div>
    </ng-template>

    <ng-template #gameMenu>
      <div class="cx-menu games" cdkMenu>
        <div class="cx-menu-label">Show</div>
        <div cdkMenuGroup>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="store.game() === null"
            (cdkMenuItemTriggered)="store.setGame(null)"
          >
            Every game
          </button>
          @for (game of store.games(); track game) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="store.game() === game"
              (cdkMenuItemTriggered)="store.setGame(game)"
            >
              {{ game }}
            </button>
          }
        </div>
      </div>
    </ng-template>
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
      gap: var(--cx-space-1);
      height: var(--cx-list-header);
      padding-left: var(--cx-space-2);
    }

    h2 {
      display: flex;
      flex: 1;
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

    /* A filter that narrows the list is marked, so an empty-looking list explains itself. */
    .cx-icon-button.on {
      background: var(--cx-select-bg);
      color: var(--cx-text-accent);
    }

    .filter {
      display: inline-flex;
      flex: none;
      align-self: flex-start;
      align-items: center;
      gap: var(--cx-space-2);
      max-width: 100%;
      height: 24px;
      padding: 0 var(--cx-space-3) 0 var(--cx-space-4);
      border: 1px solid var(--cx-select-border);
      border-radius: var(--cx-radius-pill);
      background: var(--cx-select-bg);
      color: var(--cx-text);
      font-size: 11.5px;
      cursor: pointer;
    }

    .filter span {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .filter cx-icon {
      flex: none;
      color: var(--cx-text-muted);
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
      justify-content: flex-end;
    }

    .row:has(cx-record-card) {
      justify-content: flex-start;
    }

    /* A section label sits low in its row: close to the cards it heads, apart from the ones above. */
    .section {
      display: flex;
      justify-content: space-between;
      gap: var(--cx-space-3);
      padding: 0 var(--cx-space-2) var(--cx-space-3);
      color: var(--cx-text-faint);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      line-height: 15px;
      text-transform: var(--cx-heading-transform);
    }

    .section .label {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .section .size {
      flex: none;
      font-weight: var(--cx-weight-medium);
    }

    /* The desktops write their headings larger; a list's section label stays a step below them. */
    :host-context([data-cx-skin='gnome']) .section,
    :host-context([data-cx-skin='kde']) .section {
      font-size: 11.5px;
    }

    .more {
      align-self: stretch;
      padding: var(--cx-space-3) var(--cx-space-2);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    /* Hundreds of games do not fit a menu's height. */
    .games {
      max-height: min(420px, 60vh);
      overflow-y: auto;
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

  protected readonly groupings = GROUPINGS;
  protected readonly sorts = LIBRARY_SORTS;

  /** A card fills its row but the gap below it. */
  protected readonly cardHeight = RECORD_ROW_HEIGHT - RECORD_GAP;

  protected readonly rows = computed(() =>
    buildRows(this.store.records(), this.store.grouping(), this.store.complete()),
  );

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

  protected group(grouping: string): void {
    this.store.setGrouping(grouping as LibraryGrouping);
  }

  private approach(renderedEnd: number): void {
    if (renderedEnd >= this.rows().length - LOOKAHEAD_ROWS) {
      this.store.loadMore();
    }
  }
}
