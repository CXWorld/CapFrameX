import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { MetricInfoDto } from '../../data-access/analysis-contracts';
import { OUTLIER_PERCENTAGES, RelatedMetric } from '../../data-access/aggregation-contracts';
import { Icon } from '../../ui/icon/icon';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { metricName } from './aggregation-model';
import { AggregationStore } from './aggregation-store';

/** A metric a column may show. */
interface MetricChoice {
  readonly key: string;
  readonly name: string;
}

/**
 * The options of 1.x's aggregation page: the second and third metric every run is measured by,
 * which of the three the outlier analysis compares, and how far from the median a run may lie.
 *
 * A change asks for the numbers again and is kept in the service's settings, so the next
 * aggregation starts with it, as in 1.x.
 */
@Component({
  selector: 'cx-aggregation-options',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Segmented],
  host: { class: 'cx-aggregation-options' },
  template: `
    <div class="card-h">
      <cx-icon name="adjustments-horizontal" [size]="15" />
      <h2>Options</h2>
    </div>

    <label class="field">
      <span>Second metric</span>
      <select (change)="choose('secondMetric', $event)">
        @for (choice of choices(); track choice.key) {
          <option [value]="choice.key" [selected]="choice.key === options().secondMetric">{{ choice.name }}</option>
        }
      </select>
    </label>

    <label class="field">
      <span>Third metric</span>
      <select (change)="choose('thirdMetric', $event)">
        @for (choice of choices(); track choice.key) {
          <option [value]="choice.key" [selected]="choice.key === options().thirdMetric">{{ choice.name }}</option>
        }
      </select>
    </label>

    <div class="field">
      <span aria-hidden="true">Outliers are measured on</span>
      <cx-segmented
        label="Outliers are measured on"
        [stretch]="true"
        [options]="related()"
        [selected]="options().relatedMetric"
        (selectedChange)="store.setOption({ relatedMetric: asRelated($event) })"
      />
    </div>

    <label class="field">
      <span>Outlier beyond</span>
      <select (change)="percentage($event)">
        @for (value of percentages; track value) {
          <option [value]="value" [selected]="value === options().outlierPercentage">{{ value }} %</option>
        }
      </select>
    </label>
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

    .field {
      display: flex;
      flex-direction: column;
      gap: 4px;
      min-width: 0;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    select {
      width: 100%;
      cursor: pointer;
    }

    cx-segmented {
      display: block;
    }
  `,
})
export class AggregationOptionsCard {
  protected readonly store = inject(AggregationStore);
  protected readonly options = this.store.options;
  protected readonly percentages = OUTLIER_PERCENTAGES;

  private readonly catalog = httpResource<MetricInfoDto[]>(() => '/api/analysis/metrics');

  /**
   * The metrics a column may show: 1.x's list without the average, which always stands first, and
   * without the GPU-busy metrics, which a run measured on frame times cannot give. Until the service
   * lists them, the two chosen ones, so the fields are never blank.
   */
  protected readonly choices = computed<MetricChoice[]>(() => {
    const listed = this.catalog.hasValue()
      ? this.catalog.value().filter((metric) => metric.source === 'frametimes' && metric.key !== 'average')
      : [];
    const choices: MetricChoice[] = [
      { key: 'none', name: 'None' },
      ...listed.map((metric) => ({ key: metric.key, name: metric.name })),
    ];

    for (const key of [this.options().secondMetric, this.options().thirdMetric]) {
      if (!choices.some((choice) => choice.key === key)) {
        choices.push({ key, name: metricName(key) });
      }
    }

    return choices;
  });

  /** The related metric by the names of the metrics it stands for. */
  protected readonly related = computed<SegmentedOption[]>(() => [
    { id: 'average', label: 'Average' },
    { id: 'second', label: metricName(this.options().secondMetric) },
    { id: 'third', label: metricName(this.options().thirdMetric) },
  ]);

  protected choose(field: 'secondMetric' | 'thirdMetric', event: Event): void {
    const value = (event.target as HTMLSelectElement).value;

    this.store.setOption(field === 'secondMetric' ? { secondMetric: value } : { thirdMetric: value });
  }

  protected percentage(event: Event): void {
    this.store.setOption({ outlierPercentage: Number((event.target as HTMLSelectElement).value) });
  }

  protected asRelated(id: string): RelatedMetric {
    return id as RelatedMetric;
  }
}
