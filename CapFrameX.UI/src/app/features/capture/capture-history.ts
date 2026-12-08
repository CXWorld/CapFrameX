import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { CaptureLiveMetrics, CaptureRunDto, metricShortName } from '../../data-access/capture-contracts';
import { Icon } from '../../ui/icon/icon';
import { Switch } from '../../ui/switch/switch';
import { CaptureStore } from './capture-store';

/** One row of the table: a run, the one being recorded, or a slot still to fill. */
interface HistoryRow {
  readonly key: string;
  readonly label: string;
  readonly kind: 'done' | 'live' | 'pending';
  readonly average: string;
  readonly second: string;
  readonly third: string;
  readonly deviation: string | null;
  readonly outlier: boolean;
  readonly title: string | null;
}

/**
 * The run history of a benchmark session: every run with its three metrics and its deviation from
 * the median, the run being recorded, the slots still to fill, and the result so far.
 *
 * The deviation is the outlier analysis' own quantity, so a run is marked exactly when it lies
 * further from the median than the outlier percentage. In the compact capture window the same
 * card is a short list of the last runs (`variant="list"`).
 */
@Component({
  selector: 'cx-capture-history',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Switch],
  host: { class: 'cx-capture-history', '[class.list]': 'variant() === "list"' },
  template: `
    <div class="card-h">
      <cx-icon name="history" [size]="15" />
      <h4>{{ variant() === 'list' ? 'Last runs' : 'Run history' }}</h4>
      @if (variant() === 'list') {
        <span class="inline">
          <cx-switch
            label="Aggregate the runs"
            [checked]="history()?.aggregate ?? false"
            (checkedChange)="store.saveSettings({ aggregate: $event })"
          />
          Aggregate
        </span>
      } @else {
        <cx-switch
          label="Keep runs in the history"
          [checked]="history()?.enabled ?? false"
          (checkedChange)="store.saveSettings({ useRunHistory: $event })"
        />
      }
    </div>

    @if (variant() === 'table') {
      <table class="cx-table">
        <thead>
          <tr>
            <th>Run</th>
            <th class="num">Avg</th>
            <th class="num">{{ secondName() }}</th>
            <th class="num">{{ thirdName() }}</th>
            <th class="num">Δ {{ relatedName() }}</th>
          </tr>
        </thead>
        <tbody>
          @for (row of rows(); track row.key) {
            <tr [class]="row.kind" [attr.title]="row.title">
              <td>{{ row.label }}</td>
              <td class="num"><b>{{ row.average }}</b></td>
              <td class="num">{{ row.second }}</td>
              <td class="num">{{ row.third }}</td>
              <td class="num">
                @if (row.kind === 'live') {
                  <span class="badge bad">live</span>
                } @else if (row.deviation !== null) {
                  <span class="badge" [class.bad]="row.outlier" [class.good]="!row.outlier">{{ row.deviation }}</span>
                }
              </td>
            </tr>
          } @empty {
            <tr class="pending"><td colspan="5">The history is off.</td></tr>
          }
        </tbody>
      </table>

      @if (result(); as result) {
        <div class="result">
          <p class="caption">{{ resultCaption() }}</p>
          <div class="three">
            <p class="value">{{ result.average.toFixed(1) }}<small>avg</small></p>
            <p class="value">{{ result.second.toFixed(1) }}<small>{{ secondName() }}</small></p>
            <p class="value">{{ result.third.toFixed(1) }}<small>{{ thirdName() }}</small></p>
          </div>
        </div>
      }

      <div class="setting">
        <div>
          <b>Aggregate the runs</b>
          <span>{{ aggregateDetail() }}</span>
        </div>
        <cx-switch
          label="Aggregate the runs"
          [checked]="history()?.aggregate ?? false"
          (checkedChange)="store.saveSettings({ aggregate: $event })"
        />
      </div>
    } @else {
      <ul class="runs">
        @for (row of listRows(); track row.key) {
          <li [class]="row.kind" [attr.title]="row.title">
            <span class="faint">{{ row.title }}</span>
            <span class="what">{{ row.label }}</span>
            <b>{{ row.average }}</b>
            <span class="muted">{{ row.second }}</span>
          </li>
        } @empty {
          <li class="pending"><span class="what">No runs yet.</span></li>
        }
      </ul>
      <ng-content />
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      min-height: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .card-h {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-heading-color);
    }

    h4 {
      flex: 1;
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .inline {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      letter-spacing: 0;
      text-transform: none;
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
      font-variant-numeric: tabular-nums;
      white-space: nowrap;
    }

    tr.live td:first-child {
      color: var(--cx-alert-text);
    }

    tr.pending td {
      color: var(--cx-text-faint);
    }

    tr.outlier td:first-child {
      text-decoration: line-through;
    }

    .badge {
      padding: 1px 6px;
      border-radius: var(--cx-radius-sm);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
    }

    .badge.good {
      background: var(--cx-good-bg);
      color: var(--cx-good);
    }

    .badge.bad {
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
    }

    .result {
      margin-top: auto;
    }

    .caption {
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .three {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      margin-top: 4px;
    }

    .value {
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-20);
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      white-space: nowrap;
    }

    small {
      margin-left: 3px;
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .setting {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
      padding-top: var(--cx-space-4);
      border-top: 1px solid var(--cx-line);
    }

    .setting div {
      display: flex;
      flex: 1;
      flex-direction: column;
      min-width: 0;
    }

    .setting b {
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-medium);
    }

    .setting span {
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .runs {
      display: flex;
      flex-direction: column;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .runs li {
      display: grid;
      grid-template-columns: 58px minmax(0, 1fr) auto 44px;
      align-items: center;
      gap: var(--cx-space-3);
      min-height: 30px;
      border-bottom: 1px solid var(--cx-line);
      font-size: var(--cx-text-12);
      font-variant-numeric: tabular-nums;
    }

    .runs li:last-child {
      border-bottom: 0;
    }

    .runs .what {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .runs li.live .what {
      color: var(--cx-alert-text);
    }

    .runs b {
      text-align: right;
    }

    .faint {
      color: var(--cx-text-faint);
    }

    .muted {
      color: var(--cx-text-muted);
      text-align: right;
    }
  `,
})
export class CaptureHistory {
  protected readonly store = inject(CaptureStore);

  /** A table with the result (the capture view), or a short list (the compact window). */
  readonly variant = input<'table' | 'list'>('table');

  /** The live numbers of the run being recorded. */
  readonly live = input<CaptureLiveMetrics | null>(null);

  protected readonly history = this.store.history;

  protected readonly secondName = computed(() => metricShortName(this.history()?.secondMetric ?? 'p1'));

  protected readonly thirdName = computed(() => metricShortName(this.history()?.thirdMetric ?? 'p0dot2'));

  protected readonly relatedName = computed(() => {
    const history = this.history();

    switch (history?.relatedMetric) {
      case 'average':
        return 'Avg';
      case 'third':
        return this.thirdName();
      default:
        return this.secondName();
    }
  });

  protected readonly result = computed(() => this.history()?.aggregated ?? this.history()?.resultSoFar ?? null);

  protected readonly resultCaption = computed(() => {
    const history = this.history();

    if (history?.aggregated) {
      return `Aggregated · ${history.aggregated.runs} runs`;
    }

    return `Result so far · ${history?.resultSoFar?.runs ?? 0} of ${history?.slots ?? 0} runs`;
  });

  protected readonly aggregateDetail = computed(() => {
    const history = this.history();

    if (!history) {
      return '';
    }

    const verb = this.store.settings()?.outlierHandling === 'ignore' ? 'Mark' : 'Mark and replace';

    return `${verb} outliers above ${history.outlierPercentage} % on ${this.relatedName()}`;
  });

  protected readonly rows = computed<readonly HistoryRow[]>(() => {
    const history = this.history();

    if (!history?.enabled) {
      return [];
    }

    const rows: HistoryRow[] = history.runs.map((run) => this.done(run));
    const status = this.store.status();
    const recording = this.store.running() || this.store.state() === 'processing';

    if (recording && status?.run && status.run > history.runs.length) {
      const live = this.live();

      rows.push({
        key: 'live',
        label: `${status.run} · ${this.store.state() === 'processing' ? 'processing' : this.store.state() === 'delay' ? 'starting' : 'recording'}`,
        kind: 'live',
        average: format(live?.average),
        second: '–',
        third: '–',
        deviation: null,
        outlier: false,
        title: null,
      });
    }

    for (let index = rows.length + 1; index <= history.slots; index++) {
      rows.push({ key: `pending-${index}`, label: `${index} · pending`, kind: 'pending', average: '–', second: '–', third: '–', deviation: null, outlier: false, title: null });
    }

    return rows;
  });

  /** The compact list: the run being recorded first, then the runs, newest first. */
  protected readonly listRows = computed(() => [...this.rows().filter((row) => row.kind !== 'pending')].reverse());

  private done(run: CaptureRunDto): HistoryRow {
    const time = new Date(run.capturedAt).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });

    return {
      key: `run-${run.index}-${run.capturedAt}`,
      label: this.variant() === 'list' ? `Run ${run.index} · ${run.durationSeconds.toFixed(1)} s` : `${run.index} · ${time}`,
      kind: 'done',
      average: run.average.toFixed(1),
      second: run.second.toFixed(1),
      third: run.third.toFixed(1),
      deviation: run.deviationPercent === null ? null : `${run.deviationPercent.toFixed(1)} %`,
      outlier: run.outlier,
      title: this.variant() === 'list' ? time : run.fileName,
    };
  }
}

function format(value: number | null | undefined): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '–' : value.toFixed(1);
}
