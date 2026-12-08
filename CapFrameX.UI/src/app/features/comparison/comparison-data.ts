import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';

import { AnalysisDetailsDto, MetricInfoDto } from '../../data-access/analysis-contracts';
import { ComparisonClient } from '../../data-access/comparison-client';
import { RecordDetailDto, RecordSummaryDto } from '../../data-access/contracts';
import { RecordEditor } from '../../library/record-editor';
import { RecordLibraryStore } from '../../library/record-library-store';
import { contextValue, formatDate, formatFrames, labelOf } from './comparison-labels';
import { analysisAddress, detailAddress } from './comparison-requests';
import { sortEntries } from './comparison-sort';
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

  /** Its numbers, once read; the ones before a change while the new ones are on their way. */
  readonly analysis: AnalysisDetailsDto | null;

  /** The value of each of the comparison's metrics, in their order; null where there is none. */
  readonly values: readonly (number | null)[];

  /** The share of the time lost to stutters, in percent. */
  readonly stutter: number | null;

  /** Whether its numbers are on their way. */
  readonly loading: boolean;

  /** What the sort reads besides the values. */
  readonly comment: string;
  readonly cpu: string;
  readonly gpu: string;

  /** Why it could not be read, if it could not. */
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
 * one only (`KeyedRequests`). The numbers come from the record's own analysis endpoint, for the
 * metrics the comparison shows, so they are the service's - and 1.x's - to the last digit.
 */
@Injectable()
export class ComparisonData {
  private readonly library = inject(RecordLibraryStore);
  private readonly state = inject(ComparisonState);
  private readonly client = inject(ComparisonClient);
  private readonly editor = inject(RecordEditor);

  /** The chosen records, in the order they were chosen. */
  readonly records = this.library.selectedRecords;

  private readonly catalogResource = httpResource<MetricInfoDto[]>(() => '/api/analysis/metrics');

  /**
   * The metrics a comparison can show: those computed from frame times. The GPU-busy ones are
   * left out, as 1.x leaves them out of its comparison: a capture without that column has no
   * value for them, and a bar of nothing reads as zero.
   */
  readonly catalog = computed(() =>
    (this.catalogResource.hasValue() ? this.catalogResource.value() : []).filter((metric) => metric.source === 'frametimes'),
  );

  private readonly details = new KeyedRequests<RecordDetailDto>(
    () => this.records().map((record) => detailAddress(record.id)),
    (address) => this.client.detail(address),
  );

  private readonly analysisAddresses = computed(() => {
    const metrics = this.state.metrics();

    return new Map(this.records().map((record) => [record.id, analysisAddress(record.id, metrics, null)]));
  });

  private readonly analyses = new KeyedRequests<AnalysisDetailsDto>(
    () => [...this.analysisAddresses().values()],
    (address) => this.client.analysis(address),
  );

  /**
   * The last numbers of each record, kept while new ones are on their way: another metric asks
   * every record again, and bars that dropped to nothing for the length of a request would blink.
   */
  private readonly lastAnalysis = signal<ReadonlyMap<string, AnalysisDetailsDto>>(new Map());

  /** Every chosen capture, in the order chosen, with its colour, its label and its numbers. */
  readonly entries = computed<readonly ComparisonEntry[]>(() => {
    const records = this.records();
    const choice = this.state.label();
    const custom = this.state.customLabels();
    const metrics = this.state.metrics();
    const details = this.details.answers();
    const analyses = this.analyses.answers();
    const addresses = this.analysisAddresses();
    const last = this.lastAnalysis();

    const readDetail = (id: string) => {
      const answer = details.get(detailAddress(id));

      return answer?.state === 'ready' ? answer.value : null;
    };

    const games = records.map((record) => readDetail(record.id)?.info.gameName || record.gameName || record.name);
    const severalGames = new Set(games).size > 1;

    return records.map((listed, order) => {
      const detail = readDetail(listed.id);
      const summary = detail?.summary ?? listed;
      const colorToken = `series-${(order % SERIES_COLORS) + 1}`;
      const answer = analyses.get(addresses.get(listed.id)!);
      const analysis = answer?.state === 'ready' ? answer.value : (last.get(listed.id) ?? null);
      const failed = details.get(detailAddress(listed.id));
      const byKey = new Map((analysis?.metrics ?? []).map((metric) => [metric.key.toLowerCase(), metric.value ?? null]));

      return {
        id: listed.id,
        order,
        colorToken,
        color: `var(--cx-${colorToken})`,
        summary,
        detail,
        label: labelOf(summary, detail, choice, custom.get(listed.id)),
        game: games[order],
        meta: [severalGames ? games[order] : null, formatDate(summary.createdAt), formatFrames(summary.frameCount)]
          .filter((part) => !!part)
          .join(' · '),
        analysis,
        values: metrics.map((key) => {
          const value = byKey.get(key.toLowerCase());

          return value === undefined || value === null || !Number.isFinite(value) ? null : value;
        }),
        stutter: analysis?.framePacing.stutterPercent ?? null,
        loading: answer?.state === 'loading',
        comment: contextValue('comment', summary, detail),
        cpu: contextValue('cpu', summary, detail),
        gpu: contextValue('gpu', summary, detail),
        problem:
          failed?.state === 'failed' ? failed.reason : answer?.state === 'failed' && !analysis ? answer.reason : null,
      };
    });
  });

  /** The captures in the order of the bars and the table. */
  readonly sorted = computed(() => sortEntries(this.entries(), this.state.sort()));

  /** The capture the others are measured against: the one chosen as such, else the first chosen. */
  readonly baseline = computed<ComparisonEntry | null>(() => {
    const entries = this.entries();
    const chosen = this.state.baseline();

    return entries.find((entry) => entry.id === chosen) ?? entries[0] ?? null;
  });

  /** The one game every chosen capture is of, or nothing where they are of several. */
  readonly game = computed(() => {
    const games = new Set(this.entries().map((entry) => entry.game));

    return games.size === 1 ? [...games][0] : null;
  });

  /** The processors and graphics cards the captures were taken on, each named once. */
  readonly hardware = computed(() => {
    const entries = this.entries();
    const distinct = (values: string[]) => [...new Set(values.filter((value) => value !== ''))];

    return { cpus: distinct(entries.map((entry) => entry.cpu)), gpus: distinct(entries.map((entry) => entry.gpu)) };
  });

  /** The catalogue's entry for each of the comparison's metrics, in their order. */
  readonly metrics = computed(() => {
    const catalog = this.catalog();

    return this.state.metrics().map(
      (key) =>
        catalog.find((metric) => metric.key.toLowerCase() === key.toLowerCase()) ?? {
          key,
          label: key,
          name: key,
          description: key,
          source: 'frametimes',
        },
    );
  });

  constructor() {
    // A record edited from anywhere - the list's menu, F2 - is read again: its label may come from
    // what was edited.
    effect(() => {
      const change = this.editor.lastChange();

      if (change?.kind === 'saved') {
        untracked(() => this.details.reload((address) => address === detailAddress(change.id)));
      }
    });

    effect(() => {
      const answers = this.analyses.answers();
      const addresses = this.analysisAddresses();

      untracked(() => {
        const last = new Map<string, AnalysisDetailsDto>();

        for (const [id, address] of addresses) {
          const answer = answers.get(address);
          const kept = this.lastAnalysis().get(id);

          if (answer?.state === 'ready') {
            last.set(id, answer.value);
          } else if (kept) {
            last.set(id, kept);
          }
        }

        this.lastAnalysis.set(last);
      });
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
