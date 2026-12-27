import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';

import { BridgeEvents } from '../../core/bridge/bridge-events';
import { saveFile, wordsFor } from '../../core/host/save-file';
import { rereader } from '../../core/reread';
import { AppSettings } from '../../core/settings/app-settings';
import {
  ReportColumnDto,
  ReportRequest,
  ReportResponse,
  ReportRowDto,
  ReportSettingsPatch,
} from '../../data-access/report-contracts';
import { RecordLibraryStore } from '../../library/record-library-store';
import {
  GAME,
  ReportSort,
  ReportTable,
  SortDirection,
  averageLabel,
  formatCell,
  localDecimal,
  moveColumn,
  reportFileName,
  shownColumns,
  sortRows,
  tableCsv,
  tableText,
  withColumn,
} from './report-format';

/** A row as the table draws it: the cells already written, so a new order only moves rows. */
export interface ReportLine {
  readonly id: string;
  readonly error: string | null;
  readonly cells: readonly string[];
}

/**
 * The report view's state: the chosen records, the service's report of them, and what the user
 * set about it.
 *
 * The records are the record library's choice of several, in the order they were chosen; the view
 * has no selection of its own. One request answers all of them (`POST /api/report`), with every
 * column whichever are shown, so switching a column on needs no second request. The columns, their
 * order, the row of averages and where power comes from are the settings' report section: shown
 * at once, saved in the background, and taken back if the service refuses them.
 *
 * Provided by the view, so the report is asked for while the view is open and not after.
 */
@Injectable()
export class ReportStore {
  private readonly library = inject(RecordLibraryStore);
  private readonly settings = inject(AppSettings);
  private readonly bridge = inject(BridgeEvents);

  /** The chosen records, in the order they were chosen: this view's own choice in the library. */
  readonly ids = this.library.selection('report').ids;

  private readonly section = computed(() => this.settings.settings()?.report ?? null);

  /** A change on its way to the service, shown until the service has answered. */
  private readonly pending = signal<ReportSettingsPatch | null>(null);

  /** Whether the row of averages is shown. */
  readonly showAverageRow = computed(() => this.pending()?.showAverageRow ?? this.section()?.showAverageRow ?? false);

  /** Whether power comes from a power measurement device. */
  readonly usePmdValues = computed(() => this.pending()?.usePmdValues ?? this.section()?.usePmdValues ?? false);

  /**
   * What is asked for, as a string: a request object of equal content would be asked again, two
   * equal strings are not.
   */
  private readonly request = computed(() => {
    const ids = this.ids();

    return ids.length === 0 ? undefined : JSON.stringify({ ids, usePmdValues: this.usePmdValues() } satisfies ReportRequest);
  });

  private readonly resource = httpResource<ReportResponse>(() => {
    const request = this.request();

    return request ? { url: '/api/report', method: 'POST', body: JSON.parse(request) as ReportRequest } : undefined;
  });

  /**
   * The last report that arrived. Kept while the next is on its way, so choosing one more record
   * adds a row instead of blanking the table for the length of a request.
   */
  private readonly latest = signal<ReportResponse | null>(null);

  /** Whether a report is on its way. */
  readonly loading = this.resource.isLoading;

  /** Why the last request failed, if it did. */
  readonly failure = computed(() => (this.resource.status() === 'error' ? 'The service did not answer with a report.' : null));

  /** Every column a report has, the game first. */
  readonly allColumns = computed<readonly ReportColumnDto[]>(() => this.latest()?.columns ?? []);

  /** The columns the settings may list, in the order of the catalogue. */
  private readonly catalogue = computed(() => this.allColumns().filter((column) => column.key !== GAME).map((column) => column.key));

  /**
   * The columns shown after the game, in order. Every one where the service says nothing about
   * reports, so a service from before the section shows the whole table rather than an empty one.
   */
  readonly columnKeys = computed<readonly string[]>(
    () => this.pending()?.columns ?? this.section()?.columns ?? this.catalogue(),
  );

  /** The columns on screen, the game first. */
  readonly columns = computed(() => shownColumns(this.allColumns(), this.columnKeys()));

  /** Which of them hold numbers, which the table aligns right. */
  readonly numeric = computed(() => this.columns().map((column) => column.kind === 'number' || column.kind === 'integer'));

  /** The order of the rows; none keeps the order they were chosen in. */
  readonly sort = signal<ReportSort | null>(null);

  /** The rows, of the records still chosen, in the order on screen. */
  readonly rows = computed<readonly ReportRowDto[]>(() => {
    const chosen = new Set(this.ids());
    const rows = (this.latest()?.rows ?? []).filter((row) => chosen.has(row.id));
    const sort = this.sort();
    const column = sort ? this.allColumns().find((candidate) => candidate.key === sort.key) : undefined;

    return sort && column ? sortRows(rows, column, sort.direction) : rows;
  });

  /** The rows written out for the table, each written once per change of columns or report. */
  private readonly written = computed(() => {
    const columns = this.columns();
    const lines = new Map<string, ReportLine>();

    for (const row of this.latest()?.rows ?? []) {
      lines.set(row.id, {
        id: row.id,
        error: row.error ?? null,
        cells: columns.map((column) => formatCell(column, row.values[column.key])),
      });
    }

    return lines;
  });

  /** The rows as the table draws them, in order. */
  readonly lines = computed<readonly ReportLine[]>(() => {
    const written = this.written();

    return this.rows().map((row) => written.get(row.id)).filter((line): line is ReportLine => !!line);
  });

  /**
   * The row of averages, when it is shown and the report has one: the service's, over every row it
   * answered. A record taken out of the choice a moment ago drops out with the next answer.
   */
  readonly average = computed(() => {
    const average = this.latest()?.average;

    return this.showAverageRow() && average && this.rows().length > 1 ? average : null;
  });

  /** The row of averages written out, its first cell named. */
  readonly averageCells = computed<readonly string[] | null>(() => {
    const average = this.average();

    return average
      ? this.columns().map((column) => (column.key === GAME ? averageLabel(this.measured()) : formatCell(column, average[column.key])))
      : null;
  });

  /** How many rows have numbers: the rows the average is made of. */
  readonly measured = computed(() => this.rows().filter((row) => !row.error).length);

  /** The table as it is on screen, for the clipboard and the file. */
  readonly table = computed<ReportTable>(() => ({ columns: this.columns(), rows: this.rows(), average: this.average() }));

  /** What the last copy or save did, for a moment. */
  readonly status = signal('');

  private statusTimer: ReturnType<typeof setTimeout> | undefined;

  /** The settings changes on their way, one after the other, and how many are still out. */
  private queue: Promise<void> = Promise.resolve();
  private outstanding = 0;

  constructor() {
    effect(() => {
      if (this.resource.hasValue()) {
        const value = this.resource.value();

        untracked(() => this.latest.set(value));
      }
    });

    // An edit renames a row and a deletion ends one, in this window or another.
    const reread = rereader(this.resource);

    this.bridge.events
      .pipe(
        filter((event) => event.type === 'records.changed'),
        takeUntilDestroyed(),
      )
      .subscribe(reread);
  }

  /** Orders the rows by a column: up first, as 1.x does, then the other way on every repeat. */
  sortBy(key: string): void {
    const sort = this.sort();

    this.sort.set({ key, direction: sort?.key === key && sort.direction === 'ascending' ? 'descending' : 'ascending' });
  }

  /** Orders the rows by a column one way, or back in the order they were chosen. */
  sortTo(key: string, direction: SortDirection | null): void {
    this.sort.set(direction ? { key, direction } : null);
  }

  /** Shows or hides a column. */
  setColumn(key: string, shown: boolean): void {
    this.saveColumns(withColumn(this.columnKeys(), key, shown, this.catalogue()));
  }

  /** Moves a column a place to the left or the right. */
  moveColumn(key: string, delta: -1 | 1): void {
    this.saveColumns(moveColumn(this.columnKeys(), key, delta));
  }

  /** Shows the columns a new installation shows, in their order. */
  resetColumns(): void {
    void this.save({ resetColumns: true });
  }

  setShowAverageRow(shown: boolean): void {
    void this.save({ showAverageRow: shown });
  }

  setUsePmdValues(used: boolean): void {
    void this.save({ usePmdValues: used });
  }

  /** Puts the table on the clipboard, tab-separated, with its headings or without. */
  async copy(headings: boolean): Promise<void> {
    const table = this.table();

    try {
      await navigator.clipboard.writeText(tableText(table, { headings, decimal: localDecimal() }));
      this.say(`Copied ${table.rows.length} ${table.rows.length === 1 ? 'row' : 'rows'}${headings ? ' with headings' : ''}`);
    } catch {
      this.say('The clipboard refused the table');
    }
  }

  /** Saves the table as CSV. */
  async saveCsv(): Promise<void> {
    this.say(wordsFor(await saveFile(new Blob([tableCsv(this.table())], { type: 'text/csv' }), reportFileName(new Date()))));
  }

  private saveColumns(columns: readonly string[]): void {
    void this.save({ columns });
  }

  /**
   * Shows a change at once and sends it. What the service answers replaces it; a refusal takes it
   * back, and the interceptor says why.
   *
   * One change after the other: two columns switched in quick succession are two patches, and the
   * second must not overtake the first on its way, nor the first's answer hide the second.
   */
  private save(patch: ReportSettingsPatch): Promise<void> {
    this.pending.set({ ...this.pending(), ...patch, ...(patch.resetColumns ? { columns: undefined } : {}) });
    this.outstanding++;

    this.queue = this.queue
      .then(() => this.settings.save({ report: patch }))
      .catch(() => {
        // Said by the interceptor; the settings as the service has them are shown again.
      })
      .finally(() => {
        if (--this.outstanding === 0) {
          this.pending.set(null);
        }
      });

    return this.queue;
  }


  private say(message: string): void {
    clearTimeout(this.statusTimer);
    this.status.set(message);
    this.statusTimer = setTimeout(() => this.status.set(''), 4000);
  }
}
