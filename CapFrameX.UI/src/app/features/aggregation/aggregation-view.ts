import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { NO_CAPTURES_YET } from '../../library/no-captures';
import { RecordLibrary } from '../../library/record-library';
import { RecordLibraryStore } from '../../library/record-library-store';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Workspace } from '../../ui/workspace/workspace';
import { outlierSummary } from './aggregation-model';
import { AggregationOptionsCard } from './aggregation-options';
import { AggregationResult } from './aggregation-result';
import { AggregationRuns } from './aggregation-runs';
import { AggregationSave } from './aggregation-save';
import { AggregationStore } from './aggregation-store';

/**
 * The aggregation view: several captures of one scene joined into one record, as CapFrameX 1.x's
 * aggregation page joins them.
 *
 * The captures are chosen in the record library beside it, several at once; each one is a run.
 * The workspace shows the runs with their deviation from the median and the outlier mark, the
 * result over the runs that count, 1.x's options, and saves the result as a new record that the
 * library lists and Analysis opens. Every number is the service's.
 */
@Component({
  selector: 'cx-aggregation-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AggregationOptionsCard,
    AggregationResult,
    AggregationRuns,
    AggregationSave,
    Icon,
    PageHeader,
    RecordLibrary,
    Workspace,
  ],
  providers: [AggregationStore],
  host: { class: 'cx-aggregation-view' },
  template: `
    <cx-record-library selection="multiple" scope="aggregation" />

    <cx-workspace>
      <cx-page-header [heading]="heading()">
        <p cxSubheading class="subheading">
          @for (part of subheading(); track $index; let last = $last) {
            <span [class.bad]="part.bad">{{ part.text }}</span>
            @if (!last) {
              <span aria-hidden="true"> · </span>
            }
          }
        </p>
        <div class="actions">
          <button type="button" class="cx-button ghost" [disabled]="store.ids().length === 0" (click)="store.clear()">
            <cx-icon name="x" [size]="15" />
            Clear
          </button>
          <button
            type="button"
            class="cx-button primary"
            [disabled]="store.saveBlocked() !== null || store.saving()"
            [attr.title]="store.saveBlocked()"
            (click)="store.save()"
          >
            <cx-icon name="stack-2" [size]="15" />
            {{ store.saving() ? 'Saving…' : 'Save as new record' }}
          </button>
        </div>
      </cx-page-header>

      @if (store.ids().length === 0) {
        <div class="empty">
          <cx-icon name="stack-2" [size]="28" />
          @if (library.empty()) {
            <p class="lead">Nothing to aggregate yet.</p>
            <p>{{ noCaptures }}</p>
          } @else {
            <p class="lead">Choose the captures to aggregate in the list.</p>
            <p>
              Each capture is a run. Choose two or more of one game - a click on a card's box, or Ctrl and Shift with a
              click - and the runs are measured, their outliers marked and the result shown, ready to be saved as a new
              record.
            </p>
          }
        </div>
      } @else {
        <div class="grid">
          <div class="main">
            <cx-aggregation-runs />
            <cx-aggregation-result />
          </div>
          <div class="side">
            <cx-aggregation-options />
            <cx-aggregation-save />
          </div>
        </div>
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .subheading {
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .subheading .bad {
      color: var(--cx-alert-text);
    }

    .actions {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
    }

    /*
     * As tall as the window leaves, and never less than what it holds: where the window is too
     * short, the workspace scrolls rather than the run table shrinking to a single row.
     */
    .grid {
      display: grid;
      flex: 1 0 auto;
      grid-template-columns: minmax(0, 1fr) 288px;
      gap: var(--cx-space-5);
      min-height: 460px;
    }

    .main,
    .side {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-width: 0;
    }

    /* A narrow workspace has no room for the run table beside the options: they go under it. */
    @container cx-workspace (max-width: 760px) {
      .grid {
        grid-template-columns: minmax(0, 1fr);
      }
    }

    cx-aggregation-runs,
    cx-aggregation-save {
      flex: 1;
    }

    .empty {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-3);
      max-width: 460px;
      margin: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      line-height: 1.5;
      text-align: center;
    }

    .empty cx-icon {
      color: var(--cx-text-faint);
    }

    .empty .lead {
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-medium);
    }
  `,
})
export class AggregationView {
  protected readonly store = inject(AggregationStore);
  protected readonly library = inject(RecordLibraryStore);
  protected readonly noCaptures = NO_CAPTURES_YET;

  protected readonly heading = computed(() => this.store.preview()?.gameName || 'Aggregation');

  /** The process, how many captures count, and the outliers - those in red, as the mockup has them. */
  protected readonly subheading = computed<{ text: string; bad: boolean }[]>(() => {
    const preview = this.store.preview();
    const chosen = this.store.ids().length;

    if (chosen === 0) {
      return [{ text: 'Several captures of one scene, joined into one record', bad: false }];
    }

    if (!preview) {
      return [{ text: `${chosen} capture${chosen === 1 ? '' : 's'} chosen`, bad: false }];
    }

    const parts = [];

    if (preview.processName) {
      parts.push({ text: preview.processName, bad: false });
    }

    parts.push({
      text: preview.counted === preview.runs.length
        ? `${preview.counted} capture${preview.counted === 1 ? '' : 's'}`
        : `${preview.counted} of ${preview.runs.length} captures count`,
      bad: false,
    });

    const outliers = outlierSummary(preview);

    if (outliers) {
      parts.push({ text: outliers, bad: true });
    }

    return parts;
  });
}
