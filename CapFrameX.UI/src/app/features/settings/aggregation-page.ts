import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { silently } from '../../core/http/silent';
import { relatedMetricChoices, runMetricChoices } from '../../core/metrics/run-metrics';
import { AggregationOptions, OUTLIER_PERCENTAGES, RelatedMetric } from '../../data-access/aggregation-contracts';
import { MetricInfoDto } from '../../data-access/analysis-contracts';
import { Card } from '../../ui/card/card';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { SETTINGS_FIELD_STYLES, sendText } from './settings-fields';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * Aggregation: how saved captures are aggregated - the options of the aggregation view, which
 * keeps them here as 1.x keeps them.
 *
 * Apart from the run history of the capture view, which has its own under Capture: the history is
 * set up for a benchmark session, an aggregation for whatever is put together afterwards.
 */
@Component({
  selector: 'cx-aggregation-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Segmented, SettingRow, SettingsPageHeader],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header
      pageId="aggregation"
      [canReset]="!!store.defaults()?.aggregation"
      [resettable]="!!options()"
      (resetPage)="reset()"
    />

    @if (options(); as options) {
      <div class="cards">
        <cx-card heading="Runs">
          <cx-setting-row name="Second metric" hint="Every capture is a run, measured by its average and two more metrics.">
            <select aria-label="Second metric of an aggregation" (change)="saveMetric('secondMetric', $event)">
              @for (choice of metrics(); track choice.key) {
                <option [value]="choice.key" [selected]="choice.key === options.secondMetric">{{ choice.name }}</option>
              }
            </select>
          </cx-setting-row>
          <cx-setting-row name="Third metric">
            <select aria-label="Third metric of an aggregation" (change)="saveMetric('thirdMetric', $event)">
              @for (choice of metrics(); track choice.key) {
                <option [value]="choice.key" [selected]="choice.key === options.thirdMetric">{{ choice.name }}</option>
              }
            </select>
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Outliers">
          <cx-setting-row name="An outlier lies beyond" hint="How far from the median of the runs a run may lie.">
            <select aria-label="Outlier percentage of an aggregation" (change)="savePercentage($event)">
              @for (value of percentages; track value) {
                <option [value]="value" [selected]="value === options.outlierPercentage">{{ value }} %</option>
              }
            </select>
          </cx-setting-row>
          <cx-setting-row name="Measured on" hint="Which of the three metrics the runs are compared by.">
            <cx-segmented
              [options]="related()"
              [selected]="options.relatedMetric"
              label="Outliers of an aggregation are measured on"
              (selectedChange)="save({ relatedMetric: asRelated($event) })"
            />
          </cx-setting-row>
        </cx-card>
      </div>
    } @else if (store.settings()) {
      <p class="missing">This service has no aggregation settings.</p>
    }
  `,
  styles: [SETTINGS_PAGE_STYLES, SETTINGS_FIELD_STYLES],
})
export class AggregationPage {
  protected readonly store = inject(SettingsStore);
  protected readonly percentages = OUTLIER_PERCENTAGES;

  // Silent: without the list the pickers still show what is chosen.
  private readonly catalog = httpResource<MetricInfoDto[]>(() => ({ url: '/api/analysis/metrics', context: silently() }));

  /** The aggregation section, or nothing from a service that has none. */
  protected readonly options = computed(() => this.store.settings()?.aggregation ?? null);

  protected readonly metrics = computed(() => {
    const options = this.options();

    return runMetricChoices(this.catalog.hasValue() ? this.catalog.value() : [], options ? [options.secondMetric, options.thirdMetric] : []);
  });

  protected readonly related = computed<SegmentedOption[]>(() => {
    const options = this.options();

    return relatedMetricChoices(options?.secondMetric ?? 'none', options?.thirdMetric ?? 'none');
  });

  protected save(patch: Partial<AggregationOptions>): void {
    void this.store.save({ aggregation: patch }).catch(() => undefined);
  }

  protected saveMetric(field: 'secondMetric' | 'thirdMetric', event: Event): Promise<void> {
    return sendText(event, this.options()?.[field], (value) => this.store.save({ aggregation: { [field]: value } }));
  }

  protected savePercentage(event: Event): Promise<void> {
    const current = this.options()?.outlierPercentage;

    return sendText(event, current === undefined ? undefined : String(current), (value) =>
      this.store.save({ aggregation: { outlierPercentage: Number(value) } }),
    );
  }

  /** The options as a fresh installation has them. */
  protected reset(): void {
    const defaults = this.store.defaults()?.aggregation;

    if (defaults) {
      this.save({ ...defaults });
    }
  }

  protected asRelated(id: string): RelatedMetric {
    return id as RelatedMetric;
  }
}
