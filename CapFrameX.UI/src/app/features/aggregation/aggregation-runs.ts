import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { AggregationDeviation } from './aggregation-deviation';
import { deviationStrip, formatFps, metricName, relatedKey, runRows } from './aggregation-model';
import { AggregationStore } from './aggregation-store';

/**
 * The chosen captures as runs: each one's average, second and third metric, how far its related
 * metric lies from the median, and the outlier mark - the run history's table of the capture view,
 * for saved captures. A capture that does not count stays in its row with the service's reason.
 *
 * A run leaves the aggregation by its button, which takes the capture out of the library's choice,
 * as 1.x's Delete key takes an entry out of its table.
 */
@Component({
  selector: 'cx-aggregation-runs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [AggregationDeviation, Icon],
  host: { class: 'cx-aggregation-runs', '[class.refreshing]': 'store.loading()' },
  template: `
    <div class="card-h">
      <cx-icon name="stack-2" [size]="15" />
      <h2>Runs</h2>
      @if (medianText(); as median) {
        <span class="aside">Median {{ relatedName() }} · {{ median }}</span>
      }
    </div>

    @if (store.error(); as error) {
      <p class="failure" role="alert">{{ error }}</p>
    }

    <div class="scroll" [style.--cx-least-rows]="leastRows()" [style.--cx-stacked-rows]="stackedRows()">
      <table class="cx-table">
        <colgroup>
          <col />
          <col class="number" />
          <col class="number" />
          <col class="number" />
          <col class="deviation" />
          <col class="remove" />
        </colgroup>
        <thead>
          <tr>
            <th scope="col">Capture</th>
            <th scope="col" class="num">{{ averageName }}</th>
            <th scope="col" class="num">{{ secondName() }}</th>
            <th scope="col" class="num">{{ thirdName() }}</th>
            <th scope="col" class="num">Δ {{ relatedName() }}</th>
            <th scope="col"><span class="cx-visually-hidden">Remove</span></th>
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.id) {
            <tr [class]="row.kind">
              @if (row.kind === 'left-out') {
                <td colspan="5" class="left-out">
                  <span class="title">{{ row.title }}</span>
                  <span class="meta"> · left out: {{ row.leftOut }}</span>
                </td>
              } @else {
                <td class="capture" [attr.title]="row.title + ' · ' + row.meta">
                  <span class="title">{{ row.title }}</span>
                  <span class="meta">{{ row.meta }}</span>
                </td>
                <td class="num"><b>{{ row.average }}</b></td>
                <td class="num">{{ row.second }}</td>
                <td class="num">{{ row.third }}</td>
                <td class="num">
                  @if (row.deviation; as deviation) {
                    <span class="badge" [class.bad]="row.kind === 'outlier'" [class.good]="row.kind !== 'outlier'">
                      {{ deviation }}@if (row.kind === 'outlier') { · outlier }
                    </span>
                  }
                </td>
              }
              <td class="remove">
                <button
                  type="button"
                  class="cx-icon-button"
                  title="Remove from the aggregation"
                  [attr.aria-label]="'Remove ' + row.title + ' from the aggregation'"
                  (click)="store.remove(row.id)"
                >
                  <cx-icon name="x" [size]="14" />
                </button>
              </td>
            </tr>
          }
        </tbody>
      </table>
    </div>

    @if (strip(); as strip) {
      <cx-aggregation-deviation
        [strip]="strip"
        [metric]="relatedName()"
        [median]="medianText() ?? ''"
        [percentage]="store.options().outlierPercentage"
      />
      <p class="rule">
        A run whose {{ relatedName() }} lies more than {{ store.options().outlierPercentage }} % from the median of the
        runs is an outlier: CapFrameX 1.x's rule, and 1.x's numbers.
      </p>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    /* New numbers are on their way: the old ones stay, a little fainter, rather than blinking out. */
    :host(.refreshing) .scroll,
    :host(.refreshing) cx-aggregation-deviation {
      opacity: 0.55;
      transition: opacity 120ms 150ms;
    }

    .card-h {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-heading-color);
    }

    h2 {
      flex: 1;
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .aside {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      font-variant-numeric: tabular-nums;
    }

    .failure {
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
    }

    /*
     * The table scrolls inside the card where there are more runs than the card has room for, but
     * never shows fewer than three of them (or all, where there are fewer): its heading and that
     * many rows are the least the card is tall, and from there it takes what the window leaves.
     */
    .scroll {
      --least: calc(33px + var(--cx-least-rows, 3) * 40px);

      flex: 1 1 var(--least);
      min-height: var(--least);
      overflow-y: auto;
    }

    /*
     * In a narrow workspace the cards stand under each other and the workspace scrolls anyway;
     * a table that scrolled inside it as well would be two scroll bars for a handful of runs.
     */
    @container cx-workspace (max-width: 760px) {
      .scroll {
        --least: calc(33px + var(--cx-stacked-rows, 3) * 40px);
      }
    }

    .cx-table {
      table-layout: fixed;
    }

    col.number {
      width: 62px;
    }

    col.deviation {
      width: 116px;
    }

    col.remove {
      width: 40px;
    }

    .cx-table th:first-child,
    .cx-table td:first-child {
      padding-left: 0;
    }

    .cx-table th:last-child,
    .cx-table td:last-child {
      padding-right: 0;
    }

    .cx-table td {
      height: 40px;
      font-variant-numeric: tabular-nums;
    }

    /* The name over when it was captured and how long it is: two lines, so neither is cut short. */
    .capture span {
      display: block;
      overflow: hidden;
      line-height: 1.3;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .title {
      font-weight: var(--cx-weight-medium);
    }

    .meta {
      color: var(--cx-text-faint);
    }

    .capture .meta {
      font-size: var(--cx-text-11);
    }

    tr.outlier .title {
      text-decoration: line-through;
    }

    tr.left-out td {
      color: var(--cx-text-faint);
    }

    .left-out {
      padding-top: 6px;
      padding-bottom: 6px;
      line-height: 1.4;
      white-space: normal;
    }

    .left-out .title {
      color: var(--cx-text-muted);
    }

    .remove {
      text-align: right;
    }

    .remove .cx-icon-button {
      width: 28px;
      height: 28px;
    }

    .badge {
      padding: 1px 6px;
      border-radius: var(--cx-radius-sm);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      white-space: nowrap;
    }

    .badge.good {
      background: var(--cx-good-bg);
      color: var(--cx-good);
    }

    .badge.bad {
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
    }

    cx-aggregation-deviation {
      margin-top: auto;
    }

    .rule {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.45;
    }
  `,
})
export class AggregationRuns {
  protected readonly store = inject(AggregationStore);

  protected readonly averageName = metricName('average');
  protected readonly secondName = computed(() => metricName(this.store.options().secondMetric));
  protected readonly thirdName = computed(() => metricName(this.store.options().thirdMetric));

  protected readonly relatedName = computed(() => {
    const options = this.store.options();

    return metricName(relatedKey(options.relatedMetric, options.secondMetric, options.thirdMetric));
  });

  protected readonly rows = computed(() => {
    const preview = this.store.preview();

    return preview ? runRows(preview) : [];
  });

  /** How many rows the table shows at least before it scrolls: up to three of the runs. */
  protected readonly leastRows = computed(() => Math.min(3, Math.max(1, this.rows().length)));

  /** The same where the cards stand under each other: up to eight, so few runs never scroll twice. */
  protected readonly stackedRows = computed(() => Math.min(8, Math.max(1, this.rows().length)));

  protected readonly strip = computed(() => {
    const preview = this.store.preview();

    return preview ? deviationStrip(preview) : null;
  });

  protected readonly medianText = computed(() => {
    const median = this.store.preview()?.median;

    return median === null || median === undefined ? null : `${formatFps(median)} fps`;
  });
}
