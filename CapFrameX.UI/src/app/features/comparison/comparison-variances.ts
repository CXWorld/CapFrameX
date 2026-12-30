import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { ComparisonData, ComparisonEntry } from './comparison-data';
import { formatVariance, varianceRange } from './comparison-format';

/** One range of differences: a column, and a step of the bar. */
interface RangeColumn {
  readonly name: string;
  readonly color: string;
}

/** What one capture has in one range. */
interface Share {
  readonly name: string;
  readonly color: string;
  readonly percent: number;
  readonly text: string;
}

interface VarianceRow {
  readonly entry: ComparisonEntry;
  readonly baseline: boolean;

  /** In the order of the columns; empty while they are not read or where there are none. */
  readonly shares: readonly Share[];
}

/**
 * The variances: how far the frame times of each capture lie from the one before them, as 1.x's
 * comparison groups them - under 2 ms, 2 to 4, 4 to 8, 8 to 12 and above.
 *
 * One row per capture: its bar, which is always the whole, and the shares as numbers beside it.
 * The numbers are not a repetition: what tells two captures apart is often a tenth of a percent
 * above 12 ms, and no bar shows that. The heading of each column carries the colour of its step in
 * the bar and so is the legend. The steps are one hue from little to much (`--cx-step-1` to `-5`),
 * not the captures' own colours, which say who a row is of.
 *
 * Every capture has a row, also beyond the eight a chart draws, in the comparison's order. The
 * shares are the service's, over the comparison's frame times and inside its range.
 */
@Component({
  selector: 'cx-comparison-variances',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-comparison-variances' },
  template: `
    <header class="head">
      <h4 id="cx-comparison-variances">Variances</h4>
      <span class="note">Share of the frames by how far their {{ data.samples() === 'presents' ? 'frame time' : 'display time' }} lies from the one before</span>
    </header>

    <div class="scroll">
      <table class="cx-table" aria-labelledby="cx-comparison-variances">
        <thead>
          <tr>
            <th scope="col">Capture</th>
            <th scope="col" class="bar-column"><span class="cx-visually-hidden">Bar</span></th>
            @for (column of columns(); track column.name) {
              <th scope="col" class="num"><i class="step" [style.background]="column.color" aria-hidden="true"></i>{{ column.name }}</th>
            }
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.entry.id) {
            <tr [class.loading]="row.entry.loading">
              <th scope="row" class="who">
                <i class="swatch" [style.background]="row.entry.color" aria-hidden="true"></i>
                <span class="label" [class.strong]="row.baseline" [attr.title]="row.entry.label">{{ row.entry.label }}</span>
                @if (row.entry.problem; as problem) {
                  <span class="meta problem" [attr.title]="problem">{{ problem }}</span>
                } @else {
                  <span class="meta">{{ row.baseline ? 'baseline · ' : '' }}{{ row.entry.meta }}</span>
                }
              </th>
              <td class="bar-column">
                <div class="bar" aria-hidden="true">
                  @for (share of row.shares; track share.name) {
                    @if (share.percent > 0) {
                      <i [style.flex-grow]="share.percent" [style.background]="share.color" [attr.title]="share.name + ': ' + share.text"></i>
                    }
                  }
                </div>
              </td>
              @for (share of row.shares; track share.name) {
                <td class="num">{{ share.text }}</td>
              } @empty {
                @for (column of columns(); track column.name) {
                  <td class="num">—</td>
                }
              }
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-width: 0;
      min-height: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .head {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      align-items: baseline;
      gap: 2px var(--cx-space-5);
      margin-bottom: var(--cx-space-4);
    }

    h4 {
      flex: none;
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .note {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .scroll {
      min-height: 0;
      overflow: auto;
    }

    /* A row's heading reads as one of its cells: the table's lines and hover, the text's weight. */
    th[scope='row'] {
      height: 44px;
      border-bottom-color: var(--cx-line);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      text-align: left;
    }

    tbody tr:last-child th {
      border-bottom: 0;
    }

    tbody tr:hover th {
      background: var(--cx-hover);
    }

    .who {
      max-width: 200px;
      white-space: nowrap;
    }

    .swatch {
      display: inline-block;
      width: 9px;
      height: 9px;
      margin-right: 6px;
      border-radius: 3px;
      vertical-align: -1px;
    }

    .label {
      display: inline-block;
      overflow: hidden;
      max-width: calc(100% - 15px);
      text-overflow: ellipsis;
      vertical-align: bottom;
    }

    .label.strong {
      font-weight: var(--cx-weight-semibold);
    }

    .meta {
      display: block;
      overflow: hidden;
      padding-left: 15px;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
    }

    .meta.problem {
      color: var(--cx-alert-text);
    }

    /* The bars take what the names and the numbers leave. */
    .bar-column {
      width: 100%;
      min-width: 90px;
    }

    /* The card shows between two steps, so neighbours are told apart by more than their colour. */
    .bar {
      display: flex;
      gap: 2px;
      height: 14px;
      overflow: hidden;
      border-radius: 4px;
    }

    .bar i {
      flex: 0 1 0;
      min-width: 2px;
    }

    .step {
      display: inline-block;
      width: 9px;
      height: 9px;
      margin-right: 5px;
      border-radius: 2px;
      vertical-align: -1px;
    }

    td.num {
      white-space: nowrap;
    }

    /* The names give way first: the bars and the numbers are what the tab is for. */
    @container cx-workspace (max-width: 760px) {
      .who {
        max-width: 130px;
      }
    }

    tr {
      transition: opacity 120ms;
    }

    tr.loading {
      opacity: 0.55;
    }
  `,
})
export class ComparisonVariances {
  protected readonly data = inject(ComparisonData);

  /** The ranges, as the first capture that has them names them: they are the same for every one. */
  protected readonly columns = computed<readonly RangeColumn[]>(() =>
    (this.data.entries().find((entry) => entry.analysis?.variances?.length)?.analysis?.variances ?? []).map((share, at) => ({
      name: varianceRange(share),
      color: `var(--cx-step-${at + 1})`,
    })),
  );

  protected readonly rows = computed<readonly VarianceRow[]>(() => {
    const columns = this.columns();
    const baseline = this.data.baseline();

    return this.data.sorted().map((entry) => ({
      entry,
      baseline: entry.id === baseline?.id,
      shares: (entry.analysis?.variances ?? []).map((share, at) => ({
        ...columns[at],
        percent: share.percent,
        text: formatVariance(share.percent),
      })),
    }));
  });
}
