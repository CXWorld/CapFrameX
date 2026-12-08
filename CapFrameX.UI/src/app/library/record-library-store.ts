import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subscription, filter, firstValueFrom, forkJoin, map } from 'rxjs';

import { BridgeEvents } from '../core/bridge/bridge-events';
import { RecordSummaryDto, RecordsListResponse } from '../data-access/contracts';
import { RecordQuery, RecordsClient } from '../data-access/records-client';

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
 */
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

  /** What the service is asked: everything a page depends on except where it starts. */
  private readonly query = computed<RecordQuery>(() => ({ search: this.settledSearch() }));

  private readonly loaded = signal<Loaded>(NOTHING);
  private generation = 0;
  private request: Subscription | null = null;
  private more: Subscription | null = null;

  /** The open record as it was when it was opened, for when the list no longer holds it. */
  private readonly opened = signal<RecordSummaryDto | null>(null);

  /** The records the list holds so far, in the order the service gave them. */
  readonly records = computed<readonly RecordSummaryDto[]>(() => this.loaded().records);

  /** How many match, across all pages. */
  readonly total = computed(() => this.loaded().total);

  /** Whether the first page of the current query is still on its way. */
  readonly loading = signal(true);

  /** Whether a further page is on its way. */
  readonly loadingMore = signal(false);

  /** Whether every record that matches is in `records`. */
  readonly complete = computed(() => this.records().length >= this.total());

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
      .subscribe(() => this.refresh());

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
    effect(() => {
      const records = this.records();

      untracked(() => {
        if (records.length > 0 && !records.some((record) => record.id === this.selectedId())) {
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

  /** Opens one record. */
  select(id: string): void {
    this.selectedId.set(id);
    this.opened.set(this.records().find((record) => record.id === id) ?? null);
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
