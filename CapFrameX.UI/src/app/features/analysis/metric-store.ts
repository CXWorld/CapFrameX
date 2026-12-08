import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';

import { AppSettings } from '../../core/settings/app-settings';
import { MetricInfoDto } from '../../data-access/analysis-contracts';

/**
 * Which metric each tile shows, and which it could show.
 *
 * The tile row is a setting of the service's (`analysis.metrics`): choosing a metric patches it,
 * and the analysis asks for the new row because the request names it. A change made in another
 * window arrives as `settings.changed` and does the same.
 *
 * The list to choose from is asked for when a menu first opens - it is the same for every record,
 * and a view that is only looked at never needs it.
 */
@Injectable({ providedIn: 'root' })
export class MetricStore {
  private readonly settings = inject(AppSettings);

  /** The keys of the tiles, in order; `null` until the settings have arrived. */
  readonly configured = computed<readonly string[] | null>(() => this.settings.settings()?.analysis?.metrics ?? null);

  /** How many decimals the service rounds frame rates to, and so how many a tile shows. */
  readonly digits = computed(() => this.settings.settings()?.analysis?.fpsValuesRoundingDigits ?? 1);

  /** Whether a change is on its way to the service. */
  readonly saving = this.settings.saving;

  private readonly wanted = signal(false);

  private readonly catalog = httpResource<MetricInfoDto[]>(() => (this.wanted() ? '/api/analysis/metrics' : undefined));

  /** What a tile can show, in the service's order; empty until a menu asked. */
  readonly choices = computed<readonly MetricInfoDto[]>(() => (this.catalog.hasValue() ? this.catalog.value() : []));

  /** Asks for the list to choose from, once. */
  load(): void {
    this.wanted.set(true);
  }

  /**
   * Puts a metric on a tile.
   *
   * A metric already on another tile swaps places with the one it replaces, so a row never shows
   * the same number twice.
   *
   * @param shown the keys the tiles show now - the settings', or the analysis's own while the
   *              settings have not arrived
   */
  async choose(slot: number, key: string, shown: readonly string[]): Promise<void> {
    const next = nextTiles(this.configured() ?? shown, slot, key);

    if (next) {
      await this.settings.save({ analysis: { metrics: [...next] } });
    }
  }
}

/** The tile row after `key` was put on tile `slot`; `null` where nothing changes. */
export function nextTiles(current: readonly string[], slot: number, key: string): readonly string[] | null {
  if (slot < 0 || slot >= current.length || current[slot] === key) {
    return null;
  }

  const next = [...current];
  const elsewhere = next.indexOf(key);

  if (elsewhere >= 0) {
    next[elsewhere] = next[slot];
  }

  next[slot] = key;

  return next;
}
