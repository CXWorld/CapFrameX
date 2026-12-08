import { Injectable, computed, effect, inject, untracked } from '@angular/core';

import { ComparisonClient } from '../../data-access/comparison-client';
import { RecordDetailDto, RecordSummaryDto } from '../../data-access/contracts';
import { RecordEditor } from '../../library/record-editor';
import { RecordLibraryStore } from '../../library/record-library-store';
import { formatDate, formatFrames, labelOf } from './comparison-labels';
import { ComparisonState } from './comparison-state';
import { KeyedRequests } from './keyed-requests';

/** How many series colours there are, and so how many captures a chart draws. */
export const SERIES_COLORS = 8;

/** One chosen capture, as every part of the comparison shows it. */
export interface ComparisonEntry {
  readonly id: string;

  /** Its place in the order the records were chosen, from zero. */
  readonly order: number;

  /** Its series colour as a token name (`series-3`), for a canvas, and as a CSS value. */
  readonly colorToken: string;
  readonly color: string;

  readonly summary: RecordSummaryDto;

  /** What the capture recorded about itself, once read. */
  readonly detail: RecordDetailDto | null;

  /** What it is called in this comparison. */
  readonly label: string;

  /** The game it is of. */
  readonly game: string;

  /** The line under the label: the game where the captures are of several, when, how many frames. */
  readonly meta: string;

  /** Why its detail could not be read, if it could not. */
  readonly problem: string | null;
}

/**
 * What the service says about the chosen records.
 *
 * Provided by the comparison view, so its requests live exactly as long as the route: the record
 * library's selection is the same in every view that chooses several records, and a comparison
 * that went on reading while the report view changed that selection would be reading for nobody.
 *
 * Every record is asked for on its own, side by side; adding one to the comparison asks for that
 * one only (`KeyedRequests`).
 */
@Injectable()
export class ComparisonData {
  private readonly library = inject(RecordLibraryStore);
  private readonly state = inject(ComparisonState);
  private readonly client = inject(ComparisonClient);
  private readonly editor = inject(RecordEditor);

  /** The chosen records, in the order they were chosen. */
  readonly records = this.library.selectedRecords;

  private readonly details = new KeyedRequests<RecordDetailDto>(
    () => this.records().map((record) => detailUrl(record.id)),
    (address) => this.client.detail(address),
  );

  /** Every chosen capture, in the order chosen, with its colour and its label. */
  readonly entries = computed<readonly ComparisonEntry[]>(() => {
    const records = this.records();
    const choice = this.state.label();
    const custom = this.state.customLabels();
    const answers = this.details.answers();

    const games = records.map((record) => {
      const answer = answers.get(detailUrl(record.id));
      const detail = answer?.state === 'ready' ? answer.value : null;

      return detail?.info.gameName || record.gameName || record.name;
    });

    const severalGames = new Set(games).size > 1;

    return records.map((summary, order) => {
      const answer = answers.get(detailUrl(summary.id));
      const detail = answer?.state === 'ready' ? answer.value : null;
      const colorToken = `series-${(order % SERIES_COLORS) + 1}`;
      const game = games[order];

      return {
        id: summary.id,
        order,
        colorToken,
        color: `var(--cx-${colorToken})`,
        summary: detail?.summary ?? summary,
        detail,
        label: labelOf(detail?.summary ?? summary, detail, choice, custom.get(summary.id)),
        game,
        meta: [severalGames ? game : null, formatDate(summary.createdAt), formatFrames(summary.frameCount)]
          .filter((part) => !!part)
          .join(' · '),
        problem: answer?.state === 'failed' ? answer.reason : null,
      };
    });
  });

  /** The one game every chosen capture is of, or nothing where they are of several. */
  readonly game = computed(() => {
    const games = new Set(this.entries().map((entry) => entry.game));

    return games.size === 1 ? [...games][0] : null;
  });

  /** The processors and graphics cards the captures were taken on, each named once. */
  readonly hardware = computed(() => {
    const entries = this.entries();
    const distinct = (values: (string | null | undefined)[]) => [...new Set(values.filter((value): value is string => !!value?.trim()))];

    return {
      cpus: distinct(entries.map((entry) => entry.detail?.info.processor ?? entry.summary.processor)),
      gpus: distinct(entries.map((entry) => entry.detail?.info.gpu ?? entry.summary.gpu)),
    };
  });

  constructor() {
    // A record edited from anywhere - the list's menu, F2 - is read again: its label may come from
    // what was edited.
    effect(() => {
      const change = this.editor.lastChange();

      if (change?.kind === 'saved') {
        untracked(() => this.details.reload((address) => address === detailUrl(change.id)));
      }
    });
  }

  /** Takes one capture out of the comparison. */
  remove(id: string): void {
    if (this.library.isChosen(id)) {
      this.library.toggle(id);
    }
  }

  /** Takes every capture out. */
  clear(): void {
    this.library.clearSelection();
  }
}

function detailUrl(id: string): string {
  return `/api/records/${encodeURIComponent(id)}`;
}
