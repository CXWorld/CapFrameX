import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Injectable, Injector, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { silently } from '../core/http/silent';
import { describeError } from '../core/http/problem-details';
import { AppSettings } from '../core/settings/app-settings';
import { ImportSourcesResponse } from '../data-access/contracts';
import { ImportClient } from '../data-access/import-client';
import { RecordLibraryStore } from './record-library-store';

/** What an import did, over every folder it read. */
export interface ImportSummary {
  readonly imported: number;
  readonly alreadyKnown: number;
  readonly failed: number;

  /** What went wrong, in the service's words. */
  readonly errors: readonly string[];
}

/**
 * The first import, offered once where the captures are listed.
 *
 * The service suggests the folders CapFrameX 1.x kept its captures in and remembers whether the
 * user was asked (`settings.import.offered`): importing sets it, and so does "Not now". So the list
 * says it once - on the first start of 2.0 on a machine that had 1.x - and then never again unless
 * the user asks: the heading's import button brings the offer back while there is something to
 * import.
 *
 * The suggestions are read when the list first appears, not at start-up, and silently: a service
 * that cannot answer leaves the list without an offer rather than with an error.
 */
@Injectable({ providedIn: 'root' })
export class ImportOffer {
  private readonly client = inject(ImportClient);
  private readonly library = inject(RecordLibraryStore);

  // The settings are needed for "Not now" alone, and asked for then: taking them here would read
  // them wherever the list appears, also where nothing else needs them.
  private readonly injector = inject(Injector);

  private readonly wanted = signal(false);

  private readonly suggestions = httpResource<ImportSourcesResponse>(() =>
    this.wanted() ? { url: '/api/records/import/sources', context: silently() } : undefined,
  );

  /** Answered in this window - imported or put aside - or brought back from the heading. */
  private readonly answered = signal(false);
  private readonly reopened = signal(false);

  /** The folders worth importing from. */
  readonly sources = computed(() => (this.suggestions.hasValue() ? this.suggestions.value().sources : []));

  /** Whether an import is running. */
  readonly importing = signal(false);

  /** What the last import did, until it is dismissed. */
  readonly result = signal<ImportSummary | null>(null);

  /** Whether the list shows the offer. */
  readonly shown = computed(() => {
    if (this.importing() || this.result() !== null || this.sources().length === 0) {
      return false;
    }

    const offered = this.suggestions.hasValue() ? this.suggestions.value().offered : true;

    return this.reopened() || (!offered && !this.answered());
  });

  /** Reads the suggestions: the list calls this when it appears. */
  watch(): void {
    this.wanted.set(true);
  }

  /** Imports every suggested folder, one after the other, and keeps what they did together. */
  async accept(): Promise<void> {
    const sources = this.sources();
    const summary = { imported: 0, alreadyKnown: 0, failed: 0, errors: [] as string[] };

    this.importing.set(true);
    this.answered.set(true);
    this.reopened.set(false);

    try {
      // One after the other: the service dedupes by capture, and two folders that overlap would
      // otherwise race to import the same files.
      for (const source of sources) {
        try {
          const result = await firstValueFrom(this.client.importFolder(source.path));

          summary.imported += result.imported;
          summary.alreadyKnown += result.alreadyKnown;
          summary.failed += result.failed;
          summary.errors.push(...result.errors);
        } catch (failure) {
          const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;

          summary.failed += source.captureCount;
          summary.errors.push(described ? [described.title, described.detail].filter(Boolean).join(' ') : String(failure));
        }
      }
    } finally {
      this.importing.set(false);
    }

    this.result.set(summary);

    // The service announces new records itself; asking now has the list right when this shows.
    if (summary.imported > 0) {
      this.library.refresh();
    }

    this.suggestions.reload();
  }

  /** "Not now": the service remembers that the user was asked. */
  async decline(): Promise<void> {
    this.answered.set(true);
    this.reopened.set(false);

    try {
      await this.injector.get(AppSettings).save({ import: { offered: true } });
    } catch {
      // Reported where every failed request is. The offer stays put aside in this window, and the
      // next start asks again, which is the right thing for an answer the service never heard.
    }
  }

  /** Brings the offer back from the heading. */
  reopen(): void {
    this.result.set(null);
    this.reopened.set(true);
  }

  /** Puts the result away. */
  dismiss(): void {
    this.result.set(null);
  }
}
