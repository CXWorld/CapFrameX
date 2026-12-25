import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, filter, firstValueFrom } from 'rxjs';

import { BridgeEvents } from '../core/bridge/bridge-events';
import { describeError } from '../core/http/problem-details';
import { silently } from '../core/http/silent';
import { ImportClient } from '../data-access/import-client';
import { ImportRunDto, ImportSourcesResponse } from '../data-access/import-contracts';
import { RecordLibraryStore } from './record-library-store';

/** No import, or none anybody still wants to hear of. */
export const NO_IMPORT: ImportRunDto = {
  state: 'none',
  total: 0,
  done: 0,
  imported: 0,
  alreadyKnown: 0,
  failed: 0,
  totalBytes: 0,
  doneBytes: 0,
  waiting: false,
  failures: [],
  error: null,
};

/**
 * The import that runs in the service, and what there is to import.
 *
 * One for the page: the first start, the record list and the settings all show the same one. It goes on without any of them,
 * so a window that is opened later finds it here as well.
 */
@Injectable({ providedIn: 'root' })
export class ImportRun {
  /** How often it is asked for while it runs. The events come sooner; this is for the one that gets lost, which could be the last. */
  static readonly AskEveryMs = 1000;

  private readonly client = inject(ImportClient);
  private readonly library = inject(RecordLibraryStore);
  private readonly bridge = inject(BridgeEvents);

  private readonly wanted = signal(false);

  // Silent: a service that cannot answer leaves a page without an offer rather than with an error.
  private readonly suggestions = httpResource<ImportSourcesResponse>(() =>
    this.wanted() ? { url: '/api/records/import/sources', context: silently() } : undefined,
  );

  /** The last answer about what there is to import: kept while it is asked again, so that nothing flickers. */
  private readonly answer = computed(() => (this.suggestions.hasValue() ? this.suggestions.value() : null));

  /** Whether something changed while the service was being asked. A resource takes no second request until it has its answer. */
  private readonly outdated = signal(false);

  /** How far it is, or what came of the last one. */
  readonly run = signal<ImportRunDto>(NO_IMPORT);

  /** Why the last one could not be started or stopped, for whoever asked for it. */
  readonly refusal = signal<string | null>(null);

  readonly running = computed(() => this.run().state === 'running');

  /** Whether there is a result somebody may want to read. */
  readonly ended = computed(() => this.run().state !== 'running' && this.run().state !== 'none');

  /** The folders worth importing from. */
  readonly sources = computed(() => this.answer()?.sources ?? []);

  /** Whether the service has said, one way or the other. */
  readonly settled = computed(() => this.answer() !== null || this.suggestions.error() !== undefined);

  /** Whether the user was asked already; so until the service says otherwise. */
  readonly offered = computed(() => this.answer()?.offered ?? true);

  readonly captureCount = computed(() => this.sources().reduce((sum, source) => sum + source.captureCount, 0));

  /** About how much they take in the database, which is less than their files do. */
  readonly databaseBytes = computed(() => this.sources().reduce((sum, source) => sum + source.databaseBytes, 0));

  /** Whether the drive of the database has no room for them, as far as is known. */
  readonly tooLarge = computed(() => {
    const free = this.answer()?.freeBytes ?? null;

    return free !== null && free < this.databaseBytes();
  });

  /** What is free there, where it is known. */
  readonly freeBytes = computed(() => this.answer()?.freeBytes ?? null);

  private asking: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    this.bridge.events
      .pipe(
        filter((event) => event.type === 'import.changed'),
        takeUntilDestroyed(),
      )
      .subscribe((event) => this.take(event.payload as ImportRunDto));

    // The first start asks while the service still reads the folder: which files are copies of one capture it only knows then. An
    // import has it asked again at its end.
    this.bridge.events
      .pipe(
        filter((event) => event.type === 'records.changed' && !this.running()),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.count());

    effect(() => {
      if (this.outdated() && !this.suggestions.isLoading()) {
        untracked(() => this.count());
      }
    });

    inject(DestroyRef).onDestroy(() => this.stopAsking());
  }

  /** Reads what there is to import and whether an import runs: whoever shows either calls this when it appears. */
  watch(): void {
    if (!this.wanted()) {
      this.wanted.set(true);
      this.bridge.connect();
      void this.ask();
    }
  }

  /** Starts one, of a folder the user named or of everything there is. Answers whether it runs. */
  start(path?: string): Promise<boolean> {
    return this.tell(this.client.start(path));
  }

  /** Stops it after the file it is at. */
  stop(): Promise<boolean> {
    return this.tell(this.client.cancel());
  }

  /** Puts the result away, in every window. */
  dismiss(): void {
    this.refusal.set(null);
    this.run.set(NO_IMPORT);
    void this.tell(this.client.dismiss());
  }

  private async tell(request: Observable<ImportRunDto>): Promise<boolean> {
    this.refusal.set(null);

    try {
      this.take(await firstValueFrom(request));

      return true;
    } catch (failure) {
      const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;

      this.refusal.set(described ? [described.title, described.detail].filter(Boolean).join(' ') : String(failure));

      return false;
    }
  }

  private async ask(): Promise<void> {
    try {
      this.take(await firstValueFrom(this.client.run()));
    } catch {
      // A service that is away for a moment is asked again; one that knows no imports has none that runs.
      if (this.running()) {
        this.askSoon();
      }
    }
  }

  private take(run: ImportRunDto): void {
    const ran = this.running();

    this.run.set(run);

    if (run.state === 'running') {
      this.askSoon();

      return;
    }

    this.stopAsking();

    if (ran) {
      // The service tells the list of new records itself; asking now has it right when the result is read.
      this.library.refresh();
      this.count();
    }
  }

  /** Asks again what there is to import: at once, or when the answer to the last question is there, which may be from before the change. */
  private count(): void {
    this.outdated.set(!this.suggestions.reload() && this.suggestions.isLoading());
  }

  private askSoon(): void {
    this.stopAsking();
    this.asking = setTimeout(() => void this.ask(), ImportRun.AskEveryMs);
  }

  private stopAsking(): void {
    if (this.asking !== null) {
      clearTimeout(this.asking);
      this.asking = null;
    }
  }
}
