import { Injectable, Injector, computed, inject, signal } from '@angular/core';

import { AppSettings } from '../core/settings/app-settings';
import { ImportRun } from './import-run';

/**
 * The import, offered where the captures are listed.
 *
 * Whoever starts CapFrameX for the first time is asked on the page for that (`features/welcome`). This is for who was not: a user
 * of 2.0 from before that page, and one whose import ended with the service before it was done. The service remembers whether the
 * user was asked (`settings.import.offered`): an import that is through sets it, and so does "Not now". Then the list says no more,
 * but for the heading's import button, which brings the offer back while there are captures that are not in the list.
 *
 * An import that runs is shown here as well, whoever started it, so that the first start can be put aside.
 */
@Injectable({ providedIn: 'root' })
export class ImportOffer {
  private readonly import = inject(ImportRun);

  // The settings are needed for "Not now" alone, and asked for then: taking them here would read
  // them wherever the list appears, also where nothing else needs them.
  private readonly injector = inject(Injector);

  /** Answered in this window - imported or put aside - or brought back from the heading. */
  private readonly answered = signal(false);
  private readonly reopened = signal(false);

  /** The folders worth importing from. */
  readonly sources = this.import.sources;

  /** Whether an import is running, or has something to say. */
  readonly importing = this.import.running;
  readonly ended = this.import.ended;

  /** Whether the list shows the offer. */
  readonly shown = computed(() => {
    if (this.importing() || this.ended() || this.sources().length === 0) {
      return false;
    }

    return this.reopened() || (!this.import.offered() && !this.answered());
  });

  /**
   * Whether the heading offers to bring it back: where captures would be new to the list. Those in the folder the service watches
   * are in it already, and that they are files as yet is for the settings to say.
   */
  readonly reopenable = computed(
    () => !this.shown() && !this.importing() && this.sources().some((source) => !source.listed),
  );

  /** Whether an earlier CapFrameX is known to have kept captures there. */
  readonly fromEarlier = computed(() => this.sources().some((source) => source.origin.startsWith('CapFrameX 1')));

  /** Reads what there is: the list calls this when it appears. */
  watch(): void {
    this.import.watch();
  }

  /** Imports everything that is suggested. */
  async accept(): Promise<void> {
    if (await this.import.start()) {
      this.answered.set(true);
      this.reopened.set(false);
    }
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
    this.dismiss();
    this.reopened.set(true);
  }

  /** Puts the result away. */
  dismiss(): void {
    if (this.ended()) {
      this.import.dismiss();
    }
  }
}
