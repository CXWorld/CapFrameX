import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { AggregationPreviewDto, AggregationResultDto } from '../../data-access/aggregation-contracts';
import { Icon } from '../../ui/icon/icon';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { formatFps, metricName, resultCaption } from './aggregation-model';
import { AggregationStore } from './aggregation-store';

/** One tile of the result. */
interface ResultTile {
  readonly label: string;
  readonly value: string;
  readonly unit: string;
  readonly detail: string;
}

const OUTLIER_CHOICES: readonly SegmentedOption[] = [
  { id: 'without', label: 'Without outliers' },
  { id: 'with', label: 'With outliers' },
];

/**
 * The aggregated result: the three metrics over the frames of the runs taken together, as tiles.
 *
 * With outliers among the runs, but not only outliers, 1.x offers to aggregate with and without
 * them; the choice here says which result the tiles show and which runs saving writes, and each
 * tile names the other result under its value. Where the runs cannot be aggregated, the service's
 * reason takes the place of the tiles.
 */
@Component({
  selector: 'cx-aggregation-result',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Segmented],
  host: { class: 'cx-aggregation-result', '[class.refreshing]': 'store.loading()' },
  template: `
    @if (store.preview(); as preview) {
      @if (preview.canAggregate) {
        <div class="head">
          <p class="caption">{{ caption() }}</p>
          @if (preview.withoutOutliers) {
            <cx-segmented
              label="Outliers in the result"
              [options]="choices"
              [selected]="store.includeOutliers() ? 'with' : 'without'"
              (selectedChange)="store.includeOutliers.set($event === 'with')"
            />
          }
        </div>
        <div class="tiles">
          @for (tile of tiles(); track tile.label) {
            <section class="tile" role="group" [attr.aria-label]="tile.label">
              <p class="label">{{ tile.label }}</p>
              <p class="value">{{ tile.value }}<small>{{ tile.unit }}</small></p>
              <p class="detail">{{ tile.detail }}</p>
            </section>
          }
        </div>
      } @else {
        <div class="reason" role="status">
          <cx-icon name="info-circle" [size]="16" />
          <p>{{ preview.reason }}</p>
        </div>
      }
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-4);
    }

    :host(.refreshing) .tiles {
      opacity: 0.55;
      transition: opacity 120ms 150ms;
    }

    .head {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
      min-height: 30px;
    }

    .caption {
      flex: 1;
      min-width: 0;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .tiles {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(120px, 1fr));
      gap: var(--cx-space-4);
    }

    .tile {
      min-width: 0;
      padding: var(--cx-space-4) var(--cx-space-6) 9px;
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .label {
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .value {
      margin-top: 2px;
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.2;
      white-space: nowrap;
    }

    small {
      margin-left: 4px;
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .detail {
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .reason {
      display: flex;
      align-items: flex-start;
      gap: var(--cx-space-3);
      padding: var(--cx-space-4) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-bg-subtle);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      line-height: 1.45;
    }

    .reason cx-icon {
      flex: none;
      margin-top: 1px;
      color: var(--cx-text-accent);
    }
  `,
})
export class AggregationResult {
  protected readonly store = inject(AggregationStore);
  protected readonly choices = OUTLIER_CHOICES;

  protected readonly caption = computed(() => {
    const preview = this.store.preview();

    return preview ? resultCaption(preview, this.store.includeOutliers()) : '';
  });

  protected readonly tiles = computed<ResultTile[]>(() => {
    const preview = this.store.preview();
    const shown = this.store.result();

    if (!preview || !shown) {
      return [];
    }

    const include = this.store.includeOutliers();
    const other = preview.withoutOutliers ? (include ? preview.withoutOutliers : preview.result) : null;
    const otherName = include ? 'Without outliers' : 'With outliers';
    const options = this.store.options();
    const tiles: ResultTile[] = [
      metricTile('Average', shown.average, other?.average, otherName, preview, 'average'),
    ];

    if (options.secondMetric !== 'none') {
      tiles.push(metricTile(metricName(options.secondMetric), shown.second, other?.second, otherName, preview, 'second'));
    }

    if (options.thirdMetric !== 'none') {
      tiles.push(metricTile(metricName(options.thirdMetric), shown.third, other?.third, otherName, preview, 'third'));
    }

    tiles.push(runsTile(preview, shown));

    return tiles;
  });
}

/**
 * A metric of the result. Beneath it: the other result where there is a choice, else how far the
 * runs spread on that metric.
 */
function metricTile(
  label: string,
  value: number | null | undefined,
  other: number | null | undefined,
  otherName: string,
  preview: AggregationPreviewDto,
  field: 'average' | 'second' | 'third',
): ResultTile {
  let detail: string;

  if (other !== undefined) {
    detail = `${otherName} ${formatFps(other)}`;
  } else {
    const values = preview.runs
      .filter((run) => !run.leftOut)
      .map((run) => run[field])
      .filter((entry): entry is number => entry !== null && entry !== undefined && Number.isFinite(entry));

    detail = values.length > 0 ? `Runs ${formatFps(Math.min(...values))}–${formatFps(Math.max(...values))}` : '';
  }

  return { label, value: formatFps(value), unit: 'fps', detail };
}

/** How many runs went in, and what happened to the outliers. */
function runsTile(preview: AggregationPreviewDto, shown: AggregationResultDto): ResultTile {
  let detail: string;
  const left = preview.counted - shown.runs;

  if (left > 0) {
    detail = `${left} outlier${left === 1 ? '' : 's'} left out`;
  } else if (preview.outliers > 0) {
    detail = preview.outliers === preview.counted ? 'Every run is an outlier' : 'Outliers included';
  } else {
    detail = 'No outliers';
  }

  return { label: 'Runs', value: String(shown.runs), unit: shown.runs === preview.counted ? 'runs' : `of ${preview.counted}`, detail };
}
