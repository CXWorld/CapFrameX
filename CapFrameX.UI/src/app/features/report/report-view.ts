import { CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { NO_CAPTURES_YET } from '../../library/no-captures';
import { RecordLibrary } from '../../library/record-library';
import { RecordLibraryStore } from '../../library/record-library-store';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Switch } from '../../ui/switch/switch';
import { Workspace } from '../../ui/workspace/workspace';
import { GAME } from './report-format';
import { ReportColumnsMenu } from './report-columns-menu';
import { ReportStore } from './report-store';
import { ReportTable } from './report-table';

/**
 * The report: one row per chosen capture, its description and its metrics in columns, made to be
 * copied into a spreadsheet or a review (UI plan 4; CapFrameX 1.x's report view).
 *
 * The records are the record library's choice of several, its context list here; a row each, in
 * the order they were chosen until a heading orders them. The header holds the column picker, the
 * copy menu - tab-separated, with the headings or without, as 1.x copies - and Save CSV; below it
 * the two switches 1.x's report has, the row of averages and the power from a measurement device.
 * The store is the view's, so the report is asked for while the view is open.
 */
@Component({
  selector: 'cx-report-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon, PageHeader, RecordLibrary, ReportColumnsMenu, ReportTable, Switch, Workspace],
  providers: [ReportStore],
  host: { class: 'cx-report-view' },
  template: `
    <cx-record-library selection="multiple" scope="report" />

    <cx-workspace>
      <cx-page-header heading="Report" [subheading]="subheading()">
        <div class="actions">
          <cx-report-columns-menu />
          <button type="button" class="cx-button" [cdkMenuTriggerFor]="copyMenu" [disabled]="!hasRows()">
            <cx-icon name="copy" [size]="15" />
            Copy
            <cx-icon name="chevron-down" [size]="14" />
          </button>
          <button type="button" class="cx-button primary" [disabled]="!hasRows()" (click)="store.saveCsv()">
            <cx-icon name="download" [size]="15" />
            Save CSV
          </button>
        </div>
      </cx-page-header>

      <ng-template #copyMenu>
        <div class="cx-menu" cdkMenu>
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.copy(true)">Copy with headings</button>
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.copy(false)">Copy the rows only</button>
        </div>
      </ng-template>

      @if (store.ids().length === 0) {
        <div class="empty">
          <cx-icon name="file-description" [size]="28" />
          @if (library.empty()) {
            <p class="lead">Nothing to report yet</p>
            <p>{{ noCaptures }}</p>
          } @else {
            <p class="lead">Choose the captures to report</p>
            <p>
              A click on a capture in the list chooses it, a click on its box or Ctrl+click adds another,
              Shift+click a range. Each capture becomes a row, in the order you choose them.
            </p>
          }
        </div>
      } @else {
        <div class="options">
          <!-- The switch is named for a screen reader; the text beside it is the same name, for the eye. -->
          <span class="option">
            <cx-switch label="Average row" [checked]="store.showAverageRow()" (checkedChange)="store.setShowAverageRow($event)" />
            <span aria-hidden="true">Average row</span>
          </span>
          <span class="option" title="CPU and GPU power, and the frames per watt, from a power measurement device the capture recorded">
            <cx-switch label="Power from PMD" [checked]="store.usePmdValues()" (checkedChange)="store.setUsePmdValues($event)" />
            <span aria-hidden="true">Power from PMD</span>
          </span>
          <p class="hint" aria-live="polite">
            @if (store.status(); as status) {
              {{ status }}
            } @else {
              A heading sorts by its column; its menu (right click) moves or hides it.
            }
          </p>
        </div>

        @if (store.allColumns().length > 0) {
          <cx-report-table />
        } @else if (store.failure(); as failure) {
          <p class="message">{{ failure }}</p>
        } @else {
          <p class="message">Loading the report…</p>
        }
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    /* The table scrolls inside its frame, so the workspace itself does not. */
    cx-workspace {
      overflow: hidden;
    }

    .actions {
      display: flex;
      flex: none;
      gap: var(--cx-space-2);
    }

    .options {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-7);
      min-height: 24px;
    }

    .option {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      white-space: nowrap;
    }

    .hint {
      min-width: 0;
      margin-left: auto;
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .empty {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-3);
      max-width: 420px;
      margin: auto;
      color: var(--cx-text-muted);
      text-align: center;
    }

    .empty cx-icon {
      color: var(--cx-text-faint);
    }

    .empty .lead {
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-semibold);
    }

    .message {
      margin: auto;
      color: var(--cx-text-faint);
    }
  `,
})
export class ReportView {
  protected readonly store = inject(ReportStore);
  protected readonly library = inject(RecordLibraryStore);
  protected readonly noCaptures = NO_CAPTURES_YET;

  protected readonly hasRows = computed(() => this.store.lines().length > 0);

  /** "6 captures · 3 games · 21 of 39 columns · sorted by Average, highest first". */
  protected readonly subheading = computed(() => {
    const chosen = this.store.ids().length;

    if (chosen === 0) {
      return 'Nothing chosen';
    }

    const parts = [`${chosen} ${chosen === 1 ? 'capture' : 'captures'}`];
    const games = new Set(this.store.rows().map((row) => row.values[GAME]).filter((game) => typeof game === 'string'));

    if (games.size > 0) {
      parts.push(`${games.size} ${games.size === 1 ? 'game' : 'games'}`);
    }

    const all = this.store.allColumns().length - 1;

    if (all > 0) {
      parts.push(`${this.store.columns().length - 1} of ${all} columns`);
    }

    const sort = this.store.sort();
    const column = sort ? this.store.allColumns().find((candidate) => candidate.key === sort.key) : undefined;

    if (sort && column) {
      parts.push(`sorted by ${column.name}, ${order(column.kind, sort.direction === 'ascending')}`);
    }

    return parts.join(' · ');
  });
}

/** How an order reads for a kind of value. */
function order(kind: string, ascending: boolean): string {
  switch (kind) {
    case 'number':
    case 'integer':
      return ascending ? 'lowest first' : 'highest first';
    case 'date':
    case 'time':
      return ascending ? 'earliest first' : 'latest first';
    default:
      return ascending ? 'A to Z' : 'Z to A';
  }
}
