import {
  CdkContextMenuTrigger,
  CdkMenu,
  CdkMenuGroup,
  CdkMenuItem,
  CdkMenuItemRadio,
  CdkMenuTrigger,
} from '@angular/cdk/menu';
import { CdkVirtualForOf, CdkVirtualScrollViewport } from '@angular/cdk/scrolling';
import {
  ChangeDetectionStrategy,
  Component,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';

import { HostFiles } from '../core/host/host-files';
import { SearchRequest } from '../core/shell/search-request';
import { OPENED } from '../share/share-wording';
import { Icon } from '../ui/icon/icon';
import { RecordCard } from '../ui/record-card/record-card';
import { SearchField } from '../ui/search-field/search-field';
import { Segmented, SegmentedOption } from '../ui/segmented/segmented';
import { ImportOffer } from './import-offer';
import { ImportProgress } from './import-progress';
import { ImportRun } from './import-run';
import { RecordEditor } from './record-editor';
import { RecordExport } from './record-export';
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
 *
 * The keyboard: the list is one stop in the tab order (a `listbox` with `aria-activedescendant`),
 * and inside it a cursor - the active card - moves with the arrow keys, Page Up and Page Down,
 * Home and End; Enter or Space opens the card under it. The arrow down key in the search field
 * moves into the list. End reads every page first, so it lands on the last record there is.
 * F2 edits the record under the cursor and Delete deletes it, as the card's context menu does.
 *
 * ## Choosing several records
 *
 *     <cx-record-library selection="multiple" scope="comparison" [seriesColors]="true" />
 *
 * `selection` is `single` by default: a click or Enter opens one record, the store's `selectedId`.
 * With `multiple` the list chooses any number for a view that works on several. Every such view
 * has a choice of its own, named by `scope`, and reads it from the store under the same name:
 * `RecordLibraryStore.selection('comparison')` gives `records()` and `ids()` in the order they
 * were chosen, `toggle(id)`, `clear()` and `choose(records)`. The list then works like a file
 * manager's:
 * - a click chooses that record alone, a click on its box adds it or takes it out, Ctrl+click
 *   too, Shift+click chooses the range from the last record chosen, Ctrl+Shift+click adds it;
 * - Space or Enter adds or removes the record under the cursor, Shift with a movement key
 *   chooses the range from the last record chosen to where the cursor lands;
 * - the heading counts the chosen records and offers to clear them.
 * The open record is left alone: the view decides what, if anything, it opens.
 *
 * `seriesColors` gives the n-th chosen record the n-th series colour (`--cx-series-1` to `-8`, then
 * round again) on its box and sparkline, as a comparison draws it in every chart.
 *
 * A view may put a section of its own between the search and the captures - the comparison's saved
 * sets - as content marked `cxListSection`:
 *
 *     <cx-record-library selection="multiple"><cx-saved-sets cxListSection /></cx-record-library>
 */
@Component({
  selector: 'cx-record-library',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CdkContextMenuTrigger,
    CdkMenu,
    CdkMenuGroup,
    CdkMenuItem,
    CdkMenuItemRadio,
    CdkMenuTrigger,
    CdkVirtualForOf,
    CdkVirtualScrollViewport,
    Icon,
    ImportProgress,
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
        @if (multiple() && chosenIds().length > 0) {
          <span class="count">{{ chosenIds().length }} selected</span>
        } @else if (!store.loading() && store.total() > 0) {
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

      @if (offer.reopenable()) {
        <button
          type="button"
          class="cx-icon-button"
          title="Import captures"
          aria-label="Import captures"
          (click)="offer.reopen()"
        >
          <cx-icon name="file-import" [size]="16" />
        </button>
      }

      <button type="button" class="cx-icon-button" title="Open a file with captures" aria-label="Open a file with captures" (click)="picker.click()">
        <cx-icon name="folder" [size]="16" />
      </button>
      <input #picker type="file" class="cx-visually-hidden" tabindex="-1" aria-hidden="true" [accept]="opened" (change)="open(picker)" />

      @if (multiple() && chosenIds().length > 0) {
        <button
          type="button"
          class="cx-icon-button"
          title="Clear the selection"
          aria-label="Clear the selection"
          (click)="store.clearSelection(scope())"
        >
          <cx-icon name="x" [size]="16" />
        </button>
      }
    </header>

    <cx-search-field [(value)]="store.search" placeholder="Search captures" (keydown.arrowdown)="enterList($event)" />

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

    @if (offer.shown()) {
      <section class="offer" aria-labelledby="cx-import-offer">
        <p id="cx-import-offer" class="offer-title">
          {{ offer.fromEarlier() ? 'Captures from CapFrameX 1.x' : 'Captures that are only files' }}
        </p>
        <p>Import them into the database? Their files stay as they are.</p>
        <ul>
          @for (source of offer.sources(); track source.path) {
            <li [title]="source.path">
              <span class="origin">{{ source.origin }}</span>
              <span class="size">{{ source.captureCount }}</span>
            </li>
          }
        </ul>
        @if (import.refusal(); as refusal) {
          <p class="offer-error" role="alert">{{ refusal }}</p>
        }
        <div class="offer-actions">
          <button type="button" class="cx-button primary" (click)="offer.accept()">Import</button>
          <button type="button" class="cx-button ghost" (click)="offer.decline()">Not now</button>
        </div>
      </section>
    } @else if (offer.importing() || offer.ended()) {
      <section class="offer" aria-label="Import">
        <cx-import-progress [brief]="true" />
        @if (offer.importing()) {
          <div class="offer-actions">
            <button type="button" class="cx-button" (click)="import.stop()">Stop</button>
          </div>
        } @else {
          <button type="button" class="cx-icon-button close" aria-label="Close" (click)="offer.dismiss()">
            <cx-icon name="x" [size]="14" />
          </button>
        }
      </section>
    }

    <!-- A view's own section above the captures: the comparison's saved sets. -->
    <ng-content select="[cxListSection]" />

    @if (store.loading()) {
      <p class="note">Loading…</p>
    } @else if (store.records().length === 0) {
      <p class="note">
        @if (store.search()) {
          Nothing matches “{{ store.search() }}”.
        } @else if (store.game()) {
          No captures of {{ store.game() }}.
        } @else {
          No captures yet. What you capture is listed here. Older ones can be imported in Settings, Paths and storage.
        }
      </p>
    } @else {
      <cdk-virtual-scroll-viewport
        class="records"
        role="listbox"
        aria-label="Captures"
        tabindex="0"
        [class.keyboard]="keyboard()"
        [attr.aria-multiselectable]="multiple() ? 'true' : null"
        [attr.aria-activedescendant]="active() === null ? null : optionId(active()!)"
        [cxRowHeights]="heights()"
        (focus)="arrive()"
        (keydown)="key($event)"
        (mousedown)="keyboard.set(false)"
      >
        <div
          *cdkVirtualFor="let row of rows(); trackBy: trackRow; templateCacheSize: 40"
          class="row"
          [style.height.px]="rowHeight(row)"
        >
          @if (row.kind === 'record') {
            <cx-record-card
              [id]="optionId(row.record.id)"
              [record]="row.record"
              [when]="row.when"
              [titledBy]="row.titledBy"
              [selected]="!multiple() && row.record.id === store.selectedId()"
              [checkable]="multiple()"
              [checked]="multiple() && store.isChosen(row.record.id, scope())"
              [color]="colorOf(row.record.id)"
              [class.active]="row.record.id === active()"
              [style.height.px]="cardHeight"
              [cdkContextMenuTriggerFor]="cardMenu"
              [cdkContextMenuTriggerData]="{ $implicit: row.record.id }"
              (cdkMenuOpened)="active.set(row.record.id)"
              (click)="pick(row.record.id, $event)"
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

    <footer>
      <span class="said" role="status" [title]="exports.messageIn('list')">{{ exports.messageIn('list') }}</span>
      @if (!store.loading() && !exports.messageIn('list')) {
        <span>{{ footnote() }}</span>
      }
      @if (multiple() && chosenIds().length > 0) {
        <button type="button" class="cx-link" [disabled]="exports.running()" (click)="exports.several(chosenIds(), 'list')">
          Export {{ chosenIds().length }}…
        </button>
      } @else if (store.total() > 0 && !store.search() && !store.game()) {
        <!-- All there are, which a list that shows a part of them must not seem to mean. -->
        <button type="button" class="cx-link" [disabled]="exports.running()" (click)="exports.several(null, 'list')">Export all…</button>
      }
    </footer>

    <ng-template #cardMenu let-id>
      <div class="cx-menu" cdkMenu>
        @if (!multiple()) {
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.select(id)">Open</button>
        }
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="edit(id)">
          Edit info…<kbd>F2</kbd>
        </button>
        @if (exported(id); as chosen) {
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItem
            [cdkMenuItemDisabled]="exports.running()"
            (cdkMenuItemTriggered)="exports.several(chosen, 'list')"
          >
            {{ chosen.length === 1 ? 'Export as file…' : 'Export ' + chosen.length + ' captures…' }}
          </button>
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="share(chosen)">
            {{ chosen.length === 1 ? 'Share…' : 'Share ' + chosen.length + ' captures…' }}
          </button>
        }
        @if (files.available && !multiple() && isFile(id)) {
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="files.reveal(id)">Show file in folder</button>
        }
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="remove(id)">
          Delete…<kbd>Del</kbd>
        </button>
      </div>
    </ng-template>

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

    /* The import offer and what it did: a tinted note above the list, until it is answered. */
    .offer {
      position: relative;
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-2);
      padding: var(--cx-space-4) var(--cx-space-5);
      border: 1px solid var(--cx-select-border);
      border-radius: var(--cx-item-radius);
      background: var(--cx-bg-accent);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      line-height: 1.45;
    }

    .offer-title {
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-semibold);
    }

    .offer ul {
      display: flex;
      flex-direction: column;
      gap: 2px;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .offer li {
      display: flex;
      justify-content: space-between;
      gap: var(--cx-space-3);
      color: var(--cx-text);
    }

    .offer .origin {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .offer-actions {
      display: flex;
      gap: var(--cx-space-2);
      margin-top: var(--cx-space-1);
    }

    .offer-error {
      overflow: hidden;
      color: var(--cx-alert-text);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .offer .close {
      position: absolute;
      top: 6px;
      right: 6px;
      width: 24px;
      height: 24px;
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

    /* The list is one stop in the tab order; the card the keys are on carries the ring instead. */
    .records:focus-visible {
      outline: 0;
    }

    .records.keyboard:focus cx-record-card.active {
      outline: 2px solid var(--cx-text-accent);
      outline-offset: -2px;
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

    /* The count under the list, as wide as the pane, as the mockup draws it. Neither the size of the
       captures nor "Export all": see footnote. */
    footer {
      display: flex;
      flex: none;
      justify-content: space-between;
      gap: var(--cx-space-3);
      min-height: 32px;
      margin: 0 calc(-1 * var(--cx-space-4));
      padding: 8px 16px 9px;
      border-top: 1px solid var(--cx-line);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.4;
    }

    :host-context([data-cx-skin='gnome']) footer {
      border-top: 0;
    }

    footer .cx-link {
      flex: none;
    }

    .said {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .said:empty {
      display: none;
    }

    .cx-menu-item kbd {
      margin-left: auto;
      padding-left: var(--cx-space-4);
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
  protected readonly files = inject(HostFiles);
  protected readonly exports = inject(RecordExport);

  private readonly editor = inject(RecordEditor);

  /** The import, offered here to whoever was not asked at the first start, and shown while it runs. */
  protected readonly offer = inject(ImportOffer);
  protected readonly import = inject(ImportRun);

  /** One record opens, or several are chosen; see the comment above. */
  readonly selection = input<'single' | 'multiple'>('single');

  /** Whether chosen records carry the series colour they have in the charts. */
  readonly seriesColors = input(false);

  /**
   * Whose choice this list shows and edits, where it chooses several. Every view names its own and
   * reads it from the store under the same name (`RecordLibraryStore.selection(scope)`), so one
   * view's choice is not another's.
   */
  readonly scope = input('');

  /** The ids chosen in this list's scope, in the order they were chosen. */
  protected readonly chosenIds = computed(() => this.store.selection(this.scope()).ids());

  protected readonly multiple = computed(() => this.selection() === 'multiple');

  /** The series colour of each chosen record, by id. */
  private readonly colors = computed(() => {
    const colors = new Map<string, string>();

    if (this.multiple() && this.seriesColors()) {
      this.chosenIds().forEach((id, index) => colors.set(id, `var(--cx-series-${(index % 8) + 1})`));
    }

    return colors;
  });

  private readonly request = inject(SearchRequest);
  private readonly injector = inject(Injector);
  private readonly field = viewChild(SearchField);
  private readonly viewport = viewChild(CdkVirtualScrollViewport);
  private readonly rowHeights = viewChild(RowHeights);

  /** The requests there were when this list appeared; only a later one is meant for it. */
  private seen = this.request.count();

  /**
   * The footer: how many captures match, and how many are chosen in a list that chooses several.
   *
   * The mockup also gives their size. It is left out because the
   * service cannot say it cheaply: a capture it found in its folder has a file size in the index,
   * an imported one is stored as text in the database and has none, and summing that text would
   * read every capture.
   */
  protected readonly footnote = computed(() => {
    const total = this.store.total();
    const count = `${total.toLocaleString()} ${total === 1 ? 'capture' : 'captures'}`;
    const chosen = this.chosenIds().length;

    return this.multiple() && chosen > 0 ? `${chosen} selected · ${count}` : count;
  });

  protected readonly groupings = GROUPINGS;
  protected readonly opened = OPENED;
  protected readonly sorts = LIBRARY_SORTS;

  /** A card fills its row but the gap below it. */
  protected readonly cardHeight = RECORD_ROW_HEIGHT - RECORD_GAP;

  protected readonly rows = computed(() =>
    buildRows(this.store.records(), this.store.grouping(), this.store.complete()),
  );

  protected readonly heights = computed(() => this.rows().map(rowHeight));
  protected readonly rowHeight = rowHeight;

  protected readonly trackRow = (_: number, row: LibraryRow) => row.key;

  /** The record the keys are on, by id: the cursor, not the selection. */
  protected readonly active = signal<string | null>(null);

  /** Whether the list was last used from the keyboard, which is when the cursor is drawn. */
  protected readonly keyboard = signal(false);

  /** Where each record's row is. */
  private readonly rowOf = computed(() => {
    const rows = new Map<string, number>();

    this.rows().forEach((row, index) => {
      if (row.kind === 'record') {
        rows.set(row.key, index);
      }
    });

    return rows;
  });

  constructor() {
    this.offer.watch();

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

  /** The element id of a record's card, for `aria-activedescendant`. */
  protected optionId(id: string): string {
    return `cx-record-${id}`;
  }

  /** What the menu of a card exports: the captures that are chosen, if this is one of them, else this one. */
  protected exported(id: string): readonly string[] {
    const chosen = this.multiple() ? this.chosenIds() : [];

    return chosen.includes(id) ? chosen : [id];
  }

  /** Makes a file of them for somebody else. What does that is read only when it is asked for. */
  protected async share(ids: readonly string[]): Promise<void> {
    const known = new Map([...this.store.records(), ...this.store.selection(this.scope()).records()].map((record) => [record.id, record]));
    const { openShare } = await import('../share/share-dialog');
    const said = await openShare(this.injector, ids.map((id) => known.get(id)).filter((record) => record !== undefined));

    if (said) {
      this.exports.tell('list', said);
    }
  }

  /** Opens a file somebody has handed over. Dragging it into the window does the same. */
  protected async open(picker: HTMLInputElement): Promise<void> {
    const file = picker.files?.[0];

    // The same file chosen again is another choice.
    picker.value = '';

    if (file) {
      const { SharedFiles } = await import('../share/shared-files');

      await this.injector.get(SharedFiles).open(file, file.name);
    }
  }

  /** Whether a record points at its file. One in the database has none, or one it only came from. */
  protected isFile(id: string): boolean {
    return this.store.records().find((record) => record.id === id)?.inDatabase === false;
  }

  protected colorOf(id: string): string | null {
    return this.colors().get(id) ?? null;
  }

  /** A click on a card: the cursor goes where the pointer went, and the record opens or is chosen. */
  protected pick(id: string, event: MouseEvent): void {
    const cursor = this.active();

    this.active.set(id);

    if (!this.multiple()) {
      this.store.select(id);
    } else if (event.shiftKey) {
      this.store.selectRange(id, event.ctrlKey || event.metaKey, cursor, this.scope());
    } else if (event.ctrlKey || event.metaKey || (event.target as Element | null)?.closest('[data-check]')) {
      this.store.toggle(id, this.scope());
    } else {
      this.store.selectOnly(id, this.scope());
    }
  }

  /** The list took the keyboard: the cursor starts on the open record, or the first one. */
  protected arrive(): void {
    const records = this.store.records();

    if (this.active() !== null && this.rowOf().has(this.active()!)) {
      return;
    }

    const selected = this.store.selectedId();

    this.active.set(selected !== null && this.rowOf().has(selected) ? selected : (records[0]?.id ?? null));
  }

  /** From the search field into the list. */
  protected enterList(event: Event): void {
    const list = this.viewport()?.elementRef.nativeElement;

    if (list) {
      event.preventDefault();
      this.keyboard.set(true);
      list.focus();
      this.reveal(this.active());
    }
  }

  /** Opens "Edit info"; the focus comes back to the list rather than to a menu that is gone. */
  protected edit(id: string): void {
    void this.editor.edit(id, { returnFocusTo: this.viewport()?.elementRef.nativeElement });
  }

  /** Asks, then deletes; the cursor moves to the record that takes the deleted one's place. */
  protected remove(id: string): void {
    const records = this.store.records();
    const at = records.findIndex((record) => record.id === id);

    void this.editor.remove(id, { returnFocusTo: this.viewport()?.elementRef.nativeElement }).then((deleted) => {
      if (deleted && this.active() === id) {
        const next = records[at + 1] ?? records[at - 1];

        this.active.set(next?.id ?? null);
      }
    });
  }

  protected key(event: KeyboardEvent): void {
    if (event.altKey || event.ctrlKey || event.metaKey) {
      return;
    }

    const id = this.active();

    if ((event.key === 'F2' || event.key === 'Delete') && id !== null) {
      event.preventDefault();
      this.keyboard.set(true);

      if (event.key === 'F2') {
        this.edit(id);
      } else {
        this.remove(id);
      }

      return;
    }

    const handled = this.move(event.key, event.shiftKey);

    if (handled) {
      event.preventDefault();
      this.keyboard.set(true);
    }
  }

  /** What a key does in the list; whether it did anything. With Shift, a movement chooses a range. */
  private move(key: string, extend = false): boolean {
    const records = this.store.records();
    const at = records.findIndex((record) => record.id === this.active());
    const page = Math.max(1, Math.floor((this.viewport()?.getViewportSize() ?? 0) / RECORD_ROW_HEIGHT) - 1);

    switch (key) {
      case 'ArrowDown':
        return this.goTo(at < 0 ? 0 : at + 1, extend);
      case 'ArrowUp':
        return this.goTo(at < 0 ? 0 : at - 1, extend);
      case 'PageDown':
        return this.goTo(at + page, extend);
      case 'PageUp':
        return this.goTo(at - page, extend);
      case 'Home':
        return this.goTo(0, extend);
      case 'End':
        void this.store.loadAll().then(() => this.goTo(this.store.records().length - 1, extend));

        return true;
      case 'Enter':
      case ' ':
        if (this.active() !== null) {
          if (this.multiple()) {
            this.store.toggle(this.active()!, this.scope());
          } else {
            this.store.select(this.active()!);
          }
        }

        return true;
      default:
        return false;
    }
  }

  /**
   * Puts the cursor on the record at a place in the list, within its ends, and shows it. In a list
   * that chooses several, `extend` chooses the range from the last record chosen to there.
   */
  private goTo(index: number, extend = false): boolean {
    const records = this.store.records();

    if (records.length === 0) {
      return true;
    }

    const id = records[Math.min(records.length - 1, Math.max(0, index))].id;
    const cursor = this.active();

    this.active.set(id);

    if (extend && this.multiple()) {
      this.store.selectRange(id, false, cursor, this.scope());
    }

    // After the next render: the virtual list takes the heights of rows that just arrived - the
    // pages End read - only then, and scrolling before it would scroll the list it had.
    afterNextRender(() => this.reveal(id), { injector: this.injector });

    return true;
  }

  /** Scrolls as little as it takes to show a record's card, or the top of the list for the first. */
  private reveal(id: string | null): void {
    const viewport = this.viewport();
    const strategy = this.rowHeights()?.strategy;
    const row = id === null ? undefined : this.rowOf().get(id);

    if (!viewport || !strategy || row === undefined) {
      return;
    }

    // The first card is shown with its section's label above it.
    const top = row <= 1 ? 0 : strategy.offsetOf(row);
    const bottom = strategy.offsetOf(row + 1);
    const scrolled = viewport.measureScrollOffset();
    const size = viewport.getViewportSize();

    if (top < scrolled) {
      viewport.scrollToOffset(top);
    } else if (bottom > scrolled + size) {
      viewport.scrollToOffset(bottom - size);
    }
  }

  private approach(renderedEnd: number): void {
    if (renderedEnd >= this.rows().length - LOOKAHEAD_ROWS) {
      this.store.loadMore();
    }
  }
}
