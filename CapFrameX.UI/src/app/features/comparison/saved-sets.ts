import { Dialog } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, firstValueFrom } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { ErrorSurface } from '../../core/http/error-surface';
import { describeError } from '../../core/http/problem-details';
import { ComparisonClient } from '../../data-access/comparison-client';
import {
  ComparisonOptionsDto,
  ComparisonSetDto,
  ComparisonSetItemRequest,
  ComparisonSetSummaryDto,
  CreateComparisonSetRequest,
} from '../../data-access/comparison-contracts';
import { RecordSummaryDto } from '../../data-access/contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import { confirm } from '../../ui/dialog/dialog';
import { ComparisonData } from './comparison-data';
import { DEFAULT_LABEL, isLabelContext } from './comparison-labels';
import { DEFAULT_SORT, isSortKey } from './comparison-sort';
import { ComparisonState, ComparisonTab, DEFAULT_METRICS, OpenSet, isComparisonTab } from './comparison-state';
import { explain } from './keyed-requests';
import { askName } from '../../ui/dialog/name-dialog';

/** What makes two comparisons the same, for "modified": the records, their names, the arrangement. */
interface Snapshot {
  readonly items: readonly (readonly [string, string | null])[];
  readonly options: ComparisonOptionsDto;
}

/**
 * The comparisons saved under a name (`/api/comparisons`), and the one that is open.
 *
 * A set keeps its records in the order they were chosen, what the user named each, and how the
 * view showed them: metrics, labels, order, baseline, range, tab and curve. Opening one chooses its
 * records in the record library, in that order, and restores the rest. Which set is open is the
 * application's (`ComparisonState.openSet`), so going to another view and back keeps it open; it
 * is also in the URL (`ComparisonNavigator`), and the service is told, so the set opens again
 * after a restart.
 *
 * "Modified" compares what a save would write with what was saved: the records, their names and
 * the arrangement. The tab and whether the chart shows frame times or frame rates are saved with
 * a set but do not make it modified - looking at another tab is not changing the comparison.
 *
 * A record the library no longer has stays in the set (the service reports it without a record):
 * the view says which, and a save keeps it - at the end - until the user takes it out.
 *
 * Provided by the comparison view: the list is read when the view opens, again when the service
 * announces `comparisons.changed`, and not at all while another view is open.
 */
@Injectable()
export class SavedSets {
  private readonly client = inject(ComparisonClient);
  private readonly library = inject(RecordLibraryStore);
  private readonly state = inject(ComparisonState);
  private readonly data = inject(ComparisonData);
  private readonly dialog = inject(Dialog);
  private readonly errors = inject(ErrorSurface);

  /** Every saved set, A to Z. */
  readonly sets = signal<readonly ComparisonSetSummaryDto[]>([]);

  /** Whether the list has been read once. */
  readonly loaded = signal(false);

  /** The open set, or nothing. */
  readonly open = this.state.openSet.asReadonly();

  /** A set being opened, by id. */
  readonly opening = signal<string | null>(null);

  /** Whether a save is on its way. */
  readonly saving = signal(false);

  private questions = 0;

  /** Whether the comparison on screen differs from the open set as it was saved. */
  readonly modified = computed(() => {
    const open = this.open();

    return open !== null && JSON.stringify(this.snapshot()) !== open.snapshot;
  });

  constructor() {
    this.reload();

    inject(BridgeEvents)
      .events.pipe(
        filter((event) => event.type === 'comparisons.changed'),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.reload());
  }

  /** Reads the list again. Only the answer to the last question counts: one before it may come later. */
  reload(): void {
    const question = ++this.questions;

    this.client.sets().subscribe({
      next: (sets) => {
        if (question === this.questions) {
          this.sets.set(sets);
        }

        this.loaded.set(true);
      },
      error: () => this.loaded.set(true),
    });
  }

  /**
   * Opens a set: chooses its records in the library, in its order, and arranges the view as it was
   * saved. Answers the tab it was saved on, or nothing where it could not be opened.
   *
   * `quiet` is for a set nobody asked for by hand - the one that was open before a restart. Where
   * that one is gone, nothing is said: the user did nothing that could have failed.
   */
  async openSet(id: string, quiet = false): Promise<ComparisonTab | null> {
    this.opening.set(id);

    try {
      const set = await firstValueFrom(this.client.set(id));

      this.apply(set);

      return isComparisonTab(set.options.tab) ? set.options.tab : 'bars';
    } catch (failure) {
      if (!quiet) {
        this.report(failure);
      }

      return null;
    } finally {
      this.opening.set(null);
    }
  }

  /** Lets go of the open set; the comparison on screen stays as it is, unsaved. */
  close(): void {
    this.state.openSet.set(null);
    this.note(null);
  }

  /** Has the service forget the set it remembers as open: it turned out to be gone. */
  forget(): void {
    this.note(null);
  }

  /**
   * Tells the service which set is open, or that none is, where that is news to it. It keeps the
   * answer in its settings, and the view opens that set again after a restart
   * (`ComparisonNavigator`).
   */
  private note(id: string | null): void {
    if (this.state.rememberedSetId === id) {
      return;
    }

    this.state.rememberedSetId = id;
    this.client.rememberSet(id).subscribe({ error: () => undefined });
  }

  /**
   * Saves the comparison into the open set, or asks for a name where none is open. A set saved
   * meanwhile in another window is not written over: the service refuses, and the user is told.
   * Answers the set saved, or nothing.
   */
  async save(button?: HTMLElement): Promise<ComparisonSetDto | null> {
    const open = this.open();

    if (!open) {
      return this.saveAs(button);
    }

    this.saving.set(true);

    try {
      const saved = await firstValueFrom(
        this.client.updateSet(open.id, { ...this.request(), expectedRevision: open.revision }),
      );

      this.remember(saved);
      this.reload();

      return saved;
    } catch (failure) {
      this.report(failure);

      return null;
    } finally {
      this.saving.set(false);
    }
  }

  /** Saves the comparison as a new set under a name the user gives; it becomes the open one. */
  async saveAs(button?: HTMLElement): Promise<ComparisonSetDto | null> {
    const open = this.open();
    let saved: ComparisonSetDto | null = null;

    await askName(this.dialog, {
      title: open ? 'Save as a new set' : 'Save the comparison',
      subtitle: `${this.data.entries().length} captures, as they are arranged now`,
      field: 'Name of the set',
      value: open ? `${open.name} (copy)` : (this.data.game() ?? ''),
      placeholder: '285K core configurations',
      confirm: 'Save',
      maxLength: 200,
      returnFocusTo: button,
      submit: async (name) => {
        try {
          saved = await firstValueFrom(this.client.createSet({ name, ...this.request() }));

          return null;
        } catch (failure) {
          return explain(failure);
        }
      },
    });

    if (saved) {
      this.remember(saved);
      this.reload();
    }

    return saved;
  }

  /** Renames a set. */
  async rename(set: ComparisonSetSummaryDto, button?: HTMLElement): Promise<void> {
    const name = await askName(this.dialog, {
      title: 'Rename the set',
      subtitle: set.name,
      field: 'Name of the set',
      value: set.name,
      confirm: 'Rename',
      maxLength: 200,
      returnFocusTo: button,
      submit: async (typed) => {
        try {
          const renamed = await firstValueFrom(this.client.updateSet(set.id, { name: typed }));

          if (this.open()?.id === set.id) {
            this.state.openSet.update((open) => (open ? { ...open, name: renamed.name, revision: renamed.revision } : open));
          }

          return null;
        } catch (failure) {
          return explain(failure);
        }
      },
    });

    if (name !== null) {
      this.reload();
    }
  }

  /** Copies a set under a name the user gives; the copy is listed, the open set stays open. */
  async duplicate(set: ComparisonSetSummaryDto, button?: HTMLElement): Promise<void> {
    const name = await askName(this.dialog, {
      title: 'Duplicate the set',
      subtitle: set.name,
      field: 'Name of the copy',
      value: `${set.name} (copy)`,
      confirm: 'Duplicate',
      maxLength: 200,
      returnFocusTo: button,
      submit: async (typed) => {
        try {
          await firstValueFrom(this.client.duplicateSet(set.id, typed));

          return null;
        } catch (failure) {
          return explain(failure);
        }
      },
    });

    if (name !== null) {
      this.reload();
    }
  }

  /** Asks, then deletes a set. Its records stay in the library and, if it was open, on screen. */
  async remove(set: ComparisonSetSummaryDto, button?: HTMLElement): Promise<boolean> {
    const sure = await confirm(this.dialog, {
      title: 'Delete this set?',
      message: `"${set.name}" is deleted. Its ${set.recordCount} captures stay in the library.`,
      confirm: 'Delete',
      danger: true,
      returnFocusTo: button,
    });

    if (!sure) {
      return false;
    }

    try {
      await firstValueFrom(this.client.deleteSet(set.id));
    } catch (failure) {
      this.report(failure);

      return false;
    }

    if (this.open()?.id === set.id) {
      this.close();
    }

    this.reload();

    return true;
  }

  /** Takes the records the library no longer has out of the open set, and saves it. */
  async dropMissing(): Promise<void> {
    if (!this.open()) {
      return;
    }

    this.state.openSet.update((open) => (open ? { ...open, missing: [] } : open));
    await this.save();
  }

  /** The comparison on screen under the name of the open set, or what it is about: what goes into a file for somebody else. */
  toShare(): CreateComparisonSetRequest {
    const open = this.open();
    const count = this.data.entries().length;

    return { name: open?.name ?? `${this.data.game() ?? 'Comparison'}, ${count} ${count === 1 ? 'capture' : 'captures'}`, ...this.request() };
  }

  /** What a save writes: the chosen records with their names, the missing ones, the arrangement. */
  private request(): { items: ComparisonSetItemRequest[]; options: ComparisonOptionsDto } {
    const custom = this.state.customLabels();
    const present = this.data.entries().map((entry) => ({
      recordId: entry.id,
      label: custom.get(entry.id) ?? null,
      caption: `${entry.game} · ${entry.label}`,
    }));
    const missing = (this.open()?.missing ?? []).map((item) => ({ recordId: item.recordId, label: item.label ?? null, caption: item.caption ?? null }));

    return { items: [...present, ...missing], options: this.options() };
  }

  private options(): ComparisonOptionsDto {
    const label = this.state.label();
    const sort = this.state.sort();
    const range = this.state.range();
    const baseline = this.state.baseline();

    return {
      metrics: [...this.state.metrics()],
      labelFirst: label.first,
      labelSecond: label.second,
      sort: sort.key,
      descending: sort.descending,
      grouped: sort.grouped,
      // Only a baseline that is one of the records: the first is the baseline anyway.
      baseline: baseline !== null && this.library.isChosen(baseline, 'comparison') ? baseline : null,
      tab: this.state.tab(),
      rangeStart: range?.start ?? null,
      rangeEnd: range?.end ?? null,
      curve: this.state.curve(),
      samples: this.state.samples(),
    };
  }

  /** What "modified" compares; the tab and the curve left out (see above). */
  private snapshot(): Snapshot {
    const custom = this.state.customLabels();
    const options = { ...this.options() };

    delete options.tab;
    delete options.curve;

    return {
      items: [
        ...this.library.selection('comparison').ids().map((id) => [id, custom.get(id) ?? null] as const),
        ...(this.open()?.missing ?? []).map((item) => [item.recordId, item.label ?? null] as const),
      ],
      options,
    };
  }

  /** Arranges the view as a set was saved, and opens it. */
  private apply(set: ComparisonSetDto): void {
    const items = [...set.items].sort((a, b) => a.position - b.position);
    const present = items.filter((item): item is typeof item & { record: RecordSummaryDto } => !!item.record);
    const options = set.options;

    this.library.selection('comparison').choose(present.map((item) => item.record));
    this.state.customLabels.set(new Map(present.filter((item) => !!item.label).map((item) => [item.recordId, item.label!])));
    this.state.label.set({
      first: isLabelContext(options.labelFirst) && options.labelFirst !== 'none' ? options.labelFirst : DEFAULT_LABEL.first,
      second: isLabelContext(options.labelSecond) ? options.labelSecond : DEFAULT_LABEL.second,
    });
    this.state.metrics.set(options.metrics && options.metrics.length > 0 ? options.metrics.slice(0, 3) : DEFAULT_METRICS);
    this.state.sort.set({
      key: isSortKey(options.sort) ? options.sort : DEFAULT_SORT.key,
      descending: options.descending ?? DEFAULT_SORT.descending,
      grouped: options.grouped ?? DEFAULT_SORT.grouped,
    });
    this.state.baseline.set(options.baseline ?? null);
    this.state.range.set(
      options.rangeStart !== null && options.rangeStart !== undefined && options.rangeEnd !== null && options.rangeEnd !== undefined
        ? { start: options.rangeStart, end: options.rangeEnd }
        : null,
    );
    this.state.curve.set(options.curve === 'fps' ? 'fps' : 'frametimes');
    this.state.samples.set(options.samples === 'displaychange' ? 'displaychange' : 'presents');

    const missing = items.filter((item) => !item.record);

    this.state.openSet.set({ id: set.id, name: set.name, revision: set.revision, missing, snapshot: '' });
    this.state.openSet.update((open) => (open ? { ...open, snapshot: JSON.stringify(this.snapshot()) } : open));
    this.note(set.id);
  }

  /** Makes a set just saved the open one, as it now is. */
  private remember(set: ComparisonSetDto): void {
    const missing = set.items.filter((item) => !item.record);
    const open: OpenSet = { id: set.id, name: set.name, revision: set.revision, missing, snapshot: '' };

    this.state.openSet.set(open);
    this.state.openSet.set({ ...open, snapshot: JSON.stringify(this.snapshot()) });
    this.note(set.id);
  }

  private report(failure: unknown): void {
    if (failure instanceof HttpErrorResponse) {
      this.errors.report(describeError(failure));
    }
  }
}
