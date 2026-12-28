import { httpResource } from '@angular/common/http';
import { Injectable, Signal, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subscription, filter, firstValueFrom, forkJoin, map } from 'rxjs';

import { BridgeEvents } from '../core/bridge/bridge-events';
import { rereader } from '../core/reread';
import { RecordSummaryDto, RecordsListResponse } from '../data-access/contracts';
import { RecordQuery, RecordsClient } from '../data-access/records-client';
import { LibraryGrouping } from './record-rows';

/** How long the list waits after a keystroke before asking the service. */
const SEARCH_DEBOUNCE_MS = 200;

/** How many records one page holds: a few screens' worth, read while the user scrolls. */
export const PAGE_SIZE = 200;

/** The most the service hands out in one answer (`RecordListRequest.MaximumPageSize`). */
const LARGEST_PAGE = 500;

/** What the list holds for the query it was last asked. */
interface Loaded {
  readonly records: readonly RecordSummaryDto[];
  readonly total: number;
}

const NOTHING: Loaded = { records: [], total: 0 };

/** The order the list opens with, and the service's default: newest first. */
export const NEWEST_FIRST = '-created';

/** An order the list offers: the service's `sort` parameter, and what the menu calls it. */
export interface LibrarySort {
  readonly sort: string;
  readonly label: string;
}

/**
 * The orders the sort menu offers.
 *
 * The measured ones run one way only: nobody looks for their slowest capture first, and a capture
 * that was never measured goes last either way (the service's rule), so the other direction would
 * open with those.
 */
export const LIBRARY_SORTS: readonly LibrarySort[] = [
  { sort: '-created', label: 'Newest first' },
  { sort: 'created', label: 'Oldest first' },
  { sort: 'game', label: 'Game, A to Z' },
  { sort: '-game', label: 'Game, Z to A' },
  { sort: '-averagefps', label: 'Highest average' },
  { sort: '-p1fps', label: 'Highest P1' },
  { sort: '-duration', label: 'Longest' },
  { sort: '-frames', label: 'Most frames' },
];

const BY_DATE = new Set(['created', '-created']);
const BY_GAME = new Set(['game', '-game']);

/**
 * The record library: what is in it, what is selected, and what the user narrowed it to.
 *
 * A signal store rather than a state library, per the architecture plan.
 *
 * The list arrives in pages. The first one comes with every new query - a search, a game, an
 * order - and the rest when the view asks for them, which it does as the user scrolls towards the
 * end of what is there (`loadMore`) or jumps to it (`loadAll`). Every record is reachable that way,
 * and none is read before somebody scrolls near it: five thousand records are twenty-five pages,
 * and a user looking at this morning's captures reads one.
 *
 * Each query has a generation. An answer to an older one - a page that was on its way while the
 * user typed - is dropped rather than appended to the new list.
 *
 * It reloads on `records.changed`, so importing or deleting a record - in this window or another
 * one - shows up without anybody pressing refresh. A reload asks again for as much as was there, so
 * a user deep in the list stays where they were.
 *
 * The order and the sections go together: sections by date need the list in date order, sections
 * by game in game order, and an order by frame rate has none. Choosing one sets the other to fit
 * (`setSort`, `setGrouping`), so the list never shows a section twice because the order left it.
 *
 * Two selections, for two kinds of view:
 * - **the open record** (`selectedId`, `selected`, `select`): one, what Analysis shows. Something is
 *   always open once the list has a record.
 * - **the chosen records** (`selectedIds`, `selectedRecords`, `toggle`, `selectOnly`, `selectRange`,
 *   `clearSelection`, `choose`): any number, in the order they were chosen, for the views that work on
 *   several - Comparison, Aggregation, Report. They outlast a search, a filter and another order:
 *   a comparison is put together from several searches. Every view has a choice of its own, named
 *   by a scope (`selection('comparison')`, and `scope="comparison"` on the list): emptying the
 *   runs to aggregate must not empty the comparison somebody put together a view further.
 */
/** One view's choice of several records: what `RecordLibraryStore.selection(scope)` hands out. */
export interface RecordSelection {
  /** The chosen records, in the order they were chosen. */
  readonly records: Signal<readonly RecordSummaryDto[]>;

  /** Their ids, in the same order. */
  readonly ids: Signal<readonly string[]>;

  /** Chooses a record, or takes it out of the choice. */
  toggle(id: string): void;

  /** Chooses nothing. */
  clear(): void;

  /** Chooses exactly these records, in this order. */
  choose(records: readonly RecordSummaryDto[]): void;
}

/** What a scope has chosen before anything was: one array, so reading it twice is no change. */
const NONE_CHOSEN: readonly RecordSummaryDto[] = [];

@Injectable({ providedIn: 'root' })
export class RecordLibraryStore {
  private readonly bridge = inject(BridgeEvents);
  private readonly client = inject(RecordsClient);

  /** What the user typed into the search box. */
  readonly search = signal('');

  /** The search as the service sees it: only after the typing stops. */
  private readonly settledSearch = signal('');

  /** Which record is open, by id. */
  readonly selectedId = signal<string | null>(null);

  /** The one game the list is narrowed to, or nothing for all of them. */
  readonly game = signal<string | null>(null);

  /** The order, as the service's `sort` parameter. */
  readonly sort = signal(NEWEST_FIRST);

  /** How the list is divided into sections. */
  readonly grouping = signal<LibraryGrouping>('recent');

  /** What the service is asked: everything a page depends on except where it starts. */
  private readonly query = computed<RecordQuery>(() => ({
    search: this.settledSearch(),
    game: this.game() ?? undefined,
    sort: this.sort(),
  }));

  /** Whether anybody asked for the games: the list is read when the filter is opened, not before. */
  private readonly gamesWanted = signal(false);

  private readonly gamesResource = httpResource<string[]>(() => (this.gamesWanted() ? '/api/records/games' : undefined));

  private readonly rereadGames = rereader(this.gamesResource);

  /** Every game the library holds, for the filter. Empty until `loadGames` was called. */
  readonly games = computed(() => (this.gamesResource.hasValue() ? this.gamesResource.value() : []));

  private readonly loaded = signal<Loaded>(NOTHING);
  private generation = 0;
  private request: Subscription | null = null;
  private more: Subscription | null = null;

  /** The open record as it was when it was opened, for when the list no longer holds it. */
  private readonly opened = signal<RecordSummaryDto | null>(null);

  /**
   * The chosen records of every scope, as they were when chosen: the list may no longer hold them.
   * The scope without a name is the one a caller gets who names none.
   */
  private readonly choices = signal<ReadonlyMap<string, readonly RecordSummaryDto[]>>(new Map());

  /** Where a range chosen with Shift begins, per scope: the record chosen or toggled last. */
  private readonly anchors = new Map<string, string>();

  private readonly selections = new Map<string, RecordSelection>();

  /** The records the list holds so far, in the order the service gave them. */
  readonly records = computed<readonly RecordSummaryDto[]>(() => this.loaded().records);

  /** How many match, across all pages. */
  readonly total = computed(() => this.loaded().total);

  /** Whether the first page of the current query is still on its way. */
  readonly loading = signal(true);

  /** Whether a further page is on its way. */
  readonly loadingMore = signal(false);

  /**
   * Whether the service holds no capture at all, as opposed to none that matches a search or a game: a view then says how to
   * make one instead of asking for a choice there is not. Not before the service has answered.
   */
  readonly empty = computed(
    () =>
      !this.loading() &&
      this.loaded() !== NOTHING &&
      this.total() === 0 &&
      this.settledSearch() === '' &&
      this.game() === null,
  );

  /** Whether every record that matches is in `records`. */
  readonly complete = computed(() => this.records().length >= this.total());

  /** The chosen records of the scope without a name, in the order they were chosen. */
  readonly selectedRecords = computed(() => this.chosen(''));

  /** Their ids, in the same order. */
  readonly selectedIds = computed<readonly string[]>(() => this.selectedRecords().map((record) => record.id));

  private readonly chosenIds = computed(
    () => new Map([...this.choices()].map(([scope, records]) => [scope, new Set(records.map((record) => record.id))])),
  );

  /** The open record, or nothing. */
  readonly selected = computed(() => {
    const id = this.selectedId();

    if (id === null) {
      return null;
    }

    const opened = this.opened();

    return this.records().find((record) => record.id === id) ?? (opened?.id === id ? opened : null);
  });

  constructor() {
    this.bridge.connect();

    this.bridge.events
      .pipe(
        filter((event) => event.type === 'records.changed'),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        this.refresh();

        if (this.gamesWanted()) {
          this.rereadGames();
        }
      });

    // Typing narrows the list, but not on every keystroke: each one would cancel the request the
    // one before it started.
    effect((onCleanup) => {
      const typed = this.search();
      const handle = setTimeout(() => this.settledSearch.set(typed), SEARCH_DEBOUNCE_MS);

      onCleanup(() => clearTimeout(handle));
    });

    // A new query starts the list over.
    effect(() => {
      const query = this.query();

      untracked(() => this.start(query));
    });

    // Opening the view with nothing selected would show an empty workspace beside a full list.
    //
    // Only then: a search, a filter or another order changes what the list shows, not what the
    // user opened - and with pages, a record missing from the first one is not a record gone.
    effect(() => {
      const records = this.records();

      untracked(() => {
        if (records.length > 0 && this.selectedId() === null) {
          this.select(records[0].id);
        }
      });
    });
  }

  /**
   * Asks the service again, for as many records as the list holds.
   *
   * The list stays on screen meanwhile; it is replaced when the answer is complete.
   */
  refresh(): void {
    const query = this.query();
    const depth = Math.max(PAGE_SIZE, this.records().length);
    const generation = this.restart();

    this.request = this.pages(query, 0, depth).subscribe({
      next: (loaded) => {
        if (generation === this.generation) {
          this.loaded.set(loaded);
        }
      },
      error: () => this.settle(generation),
      complete: () => this.settle(generation),
    });
  }

  /** Reads the next page, unless one is on its way or there is none. */
  loadMore(): void {
    const { records, total } = this.loaded();

    if (this.loading() || this.loadingMore() || records.length >= total) {
      return;
    }

    const generation = this.generation;
    this.loadingMore.set(true);

    this.more = this.client.list({ ...this.query(), skip: records.length, take: PAGE_SIZE }).subscribe({
      next: (page) => {
        if (generation === this.generation) {
          this.append(page);
        }
      },
      error: () => this.loadingMore.set(false),
      complete: () => this.loadingMore.set(false),
    });
  }

  /**
   * Reads every page that is not there yet, for a jump to the end of the list.
   *
   * In the largest pages the service hands out, one after another: the answer to one says how
   * many are left.
   */
  async loadAll(): Promise<void> {
    const generation = this.generation;

    this.more?.unsubscribe();
    this.loadingMore.set(true);

    try {
      while (generation === this.generation && this.records().length < this.total()) {
        const page = await firstValueFrom(
          this.client.list({ ...this.query(), skip: this.records().length, take: LARGEST_PAGE }),
        );

        if (generation !== this.generation || page.records.length === 0) {
          break;
        }

        this.append(page);
      }
    } finally {
      if (generation === this.generation) {
        this.loadingMore.set(false);
      }
    }
  }

  /** Orders the list, and divides it the way that order allows. */
  setSort(sort: string): void {
    this.sort.set(sort);

    if (BY_GAME.has(sort)) {
      this.grouping.set('game');
    } else if (!BY_DATE.has(sort)) {
      this.grouping.set('none');
    } else if (this.grouping() !== 'date') {
      this.grouping.set('recent');
    }
  }

  /** Divides the list, and orders it the way those sections need, keeping the direction it had. */
  setGrouping(grouping: LibraryGrouping): void {
    this.grouping.set(grouping);

    if (grouping === 'game' && !BY_GAME.has(this.sort())) {
      this.sort.set('game');
    } else if ((grouping === 'recent' || grouping === 'date') && !BY_DATE.has(this.sort())) {
      this.sort.set(NEWEST_FIRST);
    }
  }

  /** Narrows the list to one game, or with nothing to every game again. */
  setGame(game: string | null): void {
    this.game.set(game);
  }

  /** Reads the games the library holds, again if they were read before. */
  loadGames(): void {
    if (this.gamesWanted()) {
      this.rereadGames();
    } else {
      this.gamesWanted.set(true);
    }
  }

  /** Opens one record. */
  select(id: string): void {
    this.selectedId.set(id);
    this.opened.set(this.records().find((record) => record.id === id) ?? null);
  }

  /**
   * Shows what an edit changed, wherever the record is - in the list, open, chosen - without
   * waiting for the service's `records.changed`, which reloads the list a moment later.
   */
  replace(record: RecordSummaryDto): void {
    const swap = (candidate: RecordSummaryDto) => (candidate.id === record.id ? record : candidate);

    this.loaded.update((loaded) => ({ ...loaded, records: loaded.records.map(swap) }));
    this.choices.update((choices) => new Map([...choices].map(([scope, chosen]) => [scope, chosen.map(swap)])));

    if (this.opened()?.id === record.id) {
      this.opened.set(record);
    }
  }

  /**
   * Takes a deleted record out of the list and the choice at once. Were it open, the record now in
   * its place opens - the next one, or the one before at the end of the list - so the workspace
   * does not go on showing a capture that is in the trash.
   */
  forget(id: string): void {
    const records = this.records();
    const at = records.findIndex((record) => record.id === id);

    this.loaded.update((loaded) => ({
      records: loaded.records.filter((record) => record.id !== id),
      total: at < 0 ? loaded.total : Math.max(0, loaded.total - 1),
    }));
    this.choices.update(
      (choices) => new Map([...choices].map(([scope, chosen]) => [scope, chosen.filter((record) => record.id !== id)])),
    );

    for (const [scope, anchor] of this.anchors) {
      if (anchor === id) {
        this.anchors.delete(scope);
      }
    }

    if (this.selectedId() === id) {
      const next = records[at + 1] ?? records[at - 1];

      if (next && at >= 0) {
        this.select(next.id);
      } else {
        this.selectedId.set(null);
        this.opened.set(null);
      }
    }
  }

  /**
   * The choice of one view, by its scope. The same object every time, so a view keeps it; what it
   * reads are signals, so a view sees its choice change whoever changed it - the list, or itself.
   */
  selection(scope: string): RecordSelection {
    let selection = this.selections.get(scope);

    if (!selection) {
      const records = computed(() => this.chosen(scope));

      selection = {
        records,
        ids: computed<readonly string[]>(() => records().map((record) => record.id)),
        toggle: (id) => this.toggle(id, scope),
        clear: () => this.clearSelection(scope),
        choose: (chosen) => this.choose(chosen, scope),
      };
      this.selections.set(scope, selection);
    }

    return selection;
  }

  /** Whether a record is among the chosen ones of a scope. */
  isChosen(id: string, scope = ''): boolean {
    return this.chosenIds().get(scope)?.has(id) ?? false;
  }

  /** Chooses a record, or takes it out of the choice: a click with Ctrl, a click on its box. */
  toggle(id: string, scope = ''): void {
    const record = this.find(id, scope);

    this.anchors.set(scope, id);

    if (this.isChosen(id, scope)) {
      this.setChosen(scope, this.chosen(scope).filter((candidate) => candidate.id !== id));
    } else if (record) {
      this.setChosen(scope, [...this.chosen(scope), record]);
    }
  }

  /** Chooses this record and no other: a plain click. */
  selectOnly(id: string, scope = ''): void {
    const record = this.find(id, scope);

    this.anchors.set(scope, id);
    this.setChosen(scope, record ? [record] : []);
  }

  /**
   * Chooses every record from the last one chosen to this one, in the order of the list: a click
   * with Shift. `additive` keeps what was chosen besides (Ctrl and Shift together); otherwise the
   * range is the whole choice. The range's start stays where it was, so a second Shift-click
   * changes the range rather than starting another.
   *
   * Without a start - nothing chosen yet - the range begins at `start`, where the list's cursor
   * was. Without either, or with a start the list no longer holds, it chooses this record alone.
   */
  selectRange(id: string, additive = false, start: string | null = null, scope = ''): void {
    const records = this.records();
    const to = records.findIndex((record) => record.id === id);
    const begin = this.anchors.get(scope) ?? start;
    const from = begin === null ? -1 : records.findIndex((record) => record.id === begin);

    if (begin === null) {
      this.anchors.delete(scope);
    } else {
      this.anchors.set(scope, begin);
    }

    if (to < 0) {
      return;
    }

    if (from < 0) {
      this.selectOnly(id, scope);

      return;
    }

    const range = records.slice(Math.min(from, to), Math.max(from, to) + 1);

    if (additive) {
      const inRange = new Set(range.map((record) => record.id));
      const kept = this.chosen(scope).filter((record) => !inRange.has(record.id));

      this.setChosen(scope, [...kept, ...range]);
    } else {
      this.setChosen(scope, range);
    }
  }

  /** Chooses nothing. */
  clearSelection(scope = ''): void {
    this.anchors.delete(scope);
    this.setChosen(scope, []);
  }

  /**
   * Chooses exactly these records, in this order: a saved comparison being opened. They need not
   * be in the list - a search may hide them, or a page not read yet hold them - which is why the
   * records come whole rather than by id. A record named twice is chosen once.
   */
  choose(records: readonly RecordSummaryDto[], scope = ''): void {
    const seen = new Set<string>();

    this.anchors.delete(scope);
    this.setChosen(scope, records.filter((record) => !seen.has(record.id) && seen.add(record.id)));
  }

  private chosen(scope: string): readonly RecordSummaryDto[] {
    return this.choices().get(scope) ?? NONE_CHOSEN;
  }

  private setChosen(scope: string, records: readonly RecordSummaryDto[]): void {
    this.choices.update((choices) => new Map(choices).set(scope, records));
  }

  private find(id: string, scope: string): RecordSummaryDto | undefined {
    return this.records().find((record) => record.id === id) ?? this.chosen(scope).find((record) => record.id === id);
  }

  /** Starts the list over for a new query. */
  private start(query: RecordQuery): void {
    const generation = this.restart();

    this.loading.set(true);
    this.loaded.set(NOTHING);

    this.request = this.client.list({ ...query, take: PAGE_SIZE }).subscribe({
      next: (page) => {
        if (generation === this.generation) {
          this.loaded.set({ records: page.records, total: page.total });
        }
      },
      error: () => this.settle(generation),
      complete: () => this.settle(generation),
    });
  }

  /** Forgets what was on its way and returns the generation the next answers have to carry. */
  private restart(): number {
    this.request?.unsubscribe();
    this.more?.unsubscribe();
    this.loadingMore.set(false);

    return ++this.generation;
  }

  private settle(generation: number): void {
    if (generation === this.generation) {
      this.loading.set(false);
    }
  }

  /**
   * Adds a page to the end.
   *
   * A record that is already there is not added twice: a capture that arrived meanwhile pushes
   * every later one a place down, so the next page starts with the last record of the one before.
   */
  private append(page: RecordsListResponse): void {
    this.loaded.update(({ records }) => {
      const known = new Set(records.map((record) => record.id));
      const added = page.records.filter((record) => !known.has(record.id));

      return { records: [...records, ...added], total: page.total };
    });
  }

  /** The records from `skip` to `skip + take`, in as few requests as the service allows, as one list. */
  private pages(query: RecordQuery, skip: number, take: number): Observable<Loaded> {
    const requests: Observable<RecordsListResponse>[] = [];

    for (let start = skip; start < skip + take; start += LARGEST_PAGE) {
      requests.push(this.client.list({ ...query, skip: start, take: Math.min(LARGEST_PAGE, skip + take - start) }));
    }

    return forkJoin(requests).pipe(
      map((answers) => {
        // The pages are read side by side, so one taken after a capture arrived overlaps the one
        // before it by a record.
        const seen = new Set<string>();
        const records = answers
          .flatMap((answer) => answer.records)
          .filter((record) => !seen.has(record.id) && seen.add(record.id));

        return { records, total: answers.at(-1)?.total ?? 0 };
      }),
    );
  }
}
