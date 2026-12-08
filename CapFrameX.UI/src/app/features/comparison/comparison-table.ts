import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { ComparisonData, ComparisonEntry } from './comparison-data';
import { Difference, difference, formatPercent, formatValue } from './comparison-format';

/** How much more of the time lost to stutters than the baseline reads as worse: a percentage point. */
const STUTTER_STEP = 1;

/** One cell of a metric: the value, and how far it lies from the baseline's. */
interface MetricCell {
  readonly key: string;
  readonly text: string;
  readonly delta: Difference | null;
}

/** One capture's row. */
interface TableRow {
  readonly entry: ComparisonEntry;
  readonly baseline: boolean;
  readonly cells: readonly MetricCell[];
  readonly stutter: string;
  readonly stutterTone: 'good' | 'bad' | 'even';
  readonly frames: string;
}

/**
 * The captures by their metrics, as a table.
 *
 * Two shapes. `differences` is the card under the bars, "Against the baseline" in the mockup: the
 * baseline's values, and for every other capture how far each metric lies from them, as 1.x's
 * relative mode reads the bars. `values` is the table of its own: every capture - also beyond the
 * eight a chart draws - with each metric's value and, beside it, its difference to the baseline,
 * the time lost to stutters and the frames analysed.
 *
 * Both in the comparison's order, and both read the numbers the bars read.
 */
@Component({
  selector: 'cx-comparison-table',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-comparison-table', '[class.values]': "shape() === 'values'" },
  template: `
    @if (shape() === 'differences') {
      <h4 id="cx-comparison-differences">Against the baseline</h4>
    }

    <div class="scroll">
      <table class="cx-table" [attr.aria-labelledby]="shape() === 'differences' ? 'cx-comparison-differences' : null" [attr.aria-label]="shape() === 'values' ? 'Captures by metric' : null">
        <thead>
          <tr>
            <th scope="col">Capture</th>
            @for (metric of data.metrics(); track metric.key) {
              <th scope="col" class="num" [attr.title]="metric.description">{{ metric.label }}</th>
            }
            <th scope="col" class="num" title="The share of the time lost to stutters">Stutter</th>
            @if (shape() === 'values') {
              <th scope="col" class="num">Frames</th>
            }
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.entry.id) {
            <tr [class.baseline]="row.baseline">
              <th scope="row" class="who">
                <i class="swatch" [style.background]="row.entry.color" aria-hidden="true"></i>
                <span class="label" [attr.title]="row.entry.label">{{ row.entry.label }}</span>
                @if (shape() === 'values') {
                  <span class="meta">{{ row.baseline ? 'baseline · ' : '' }}{{ row.entry.meta }}</span>
                }
              </th>
              @for (cell of row.cells; track cell.key; let first = $first) {
                @if (shape() === 'differences' && !row.baseline) {
                  <td class="num" [class.good]="cell.delta?.tone === 'good'" [class.bad]="cell.delta?.tone === 'bad'">
                    {{ cell.delta?.text ?? '—' }}
                  </td>
                } @else {
                  <td class="num" [class.strong]="row.baseline && (first || shape() === 'values')">
                    {{ cell.text }}
                    @if (shape() === 'values' && !row.baseline && cell.delta) {
                      <span class="delta" [class.good]="cell.delta.tone === 'good'" [class.bad]="cell.delta.tone === 'bad'">{{
                        cell.delta.text
                      }}</span>
                    }
                  </td>
                }
              }
              <td class="num" [class.bad]="row.stutterTone === 'bad'" [class.good]="row.stutterTone === 'good'">{{ row.stutter }}</td>
              @if (shape() === 'values') {
                <td class="num">{{ row.frames }}</td>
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

    h4 {
      flex: none;
      margin-bottom: var(--cx-space-4);
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .scroll {
      min-height: 0;
      overflow: auto;
    }

    table {
      width: 100%;
    }

    /* A row's heading reads as one of its cells: the table's lines and hover, the text's weight. */
    th[scope='row'] {
      height: 30px;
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
      max-width: 220px;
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

    .meta {
      display: block;
      overflow: hidden;
      padding-left: 15px;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
    }

    td {
      white-space: nowrap;
    }

    .strong,
    .baseline .label {
      font-weight: var(--cx-weight-semibold);
    }

    .good {
      color: var(--cx-good);
    }

    .bad {
      color: var(--cx-alert-text);
    }

    .delta {
      display: block;
      font-size: var(--cx-text-11);
    }

    :host(.values) .who {
      max-width: 260px;
    }
  `,
})
export class ComparisonTable {
  protected readonly data = inject(ComparisonData);

  /** The card under the bars, or the table of its own. */
  readonly shape = input<'differences' | 'values'>('differences');

  protected readonly rows = computed<readonly TableRow[]>(() => {
    const metrics = this.data.metrics();
    const baseline = this.data.baseline();
    const base = baseline?.stutter ?? null;

    return this.data.sorted().map((entry) => {
      const isBaseline = entry.id === baseline?.id;
      const stutter = entry.stutter;
      const frames = entry.analysis?.window.frameCount;

      return {
        entry,
        baseline: isBaseline,
        cells: metrics.map((metric, at) => ({
          key: metric.key,
          text: formatValue(entry.values[at]),
          delta: baseline ? difference(entry.values[at], baseline.values[at], metric.key) : null,
        })),
        stutter: formatPercent(stutter),
        stutterTone:
          isBaseline || stutter === null || base === null
            ? 'even'
            : stutter - base >= STUTTER_STEP
              ? 'bad'
              : base - stutter >= STUTTER_STEP
                ? 'good'
                : 'even',
        frames: frames === undefined ? '—' : frames.toLocaleString('en-US'),
      };
    });
  });
}
