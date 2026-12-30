import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { silently } from '../../core/http/silent';
import { RecordPowerResponse } from '../../data-access/power';
import { powerCharts } from './power-model';
import { SensorChart } from './sensor-chart';

/**
 * The measured power over the time of a capture, beside what the sensors said, as 1.x draws it: how far a sensor is off, and what it is too
 * slow for, shows only side by side.
 */
@Component({
  selector: 'cx-power-curves',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SensorChart],
  template: `
    @for (chart of charts(); track chart.title) {
      <section class="card">
        <div class="card-head">
          <h4>{{ chart.title }}</h4>
          <span class="legend">
            @for (line of chart.lines; track line.label) {
              <span><i [style.background]="'var(' + line.color + ')'"></i>{{ line.label }}</span>
            }
          </span>
        </div>
        <cx-sensor-chart [times]="chart.times" [lines]="chart.lines" [windowSeconds]="chart.seconds" [zeroBased]="true" unit="W" />
      </section>
    }
  `,
  styles: `
    :host {
      display: grid;
      flex: none;
      grid-template-columns: repeat(auto-fit, minmax(380px, 1fr));
      gap: var(--cx-space-4);
    }

    .card {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
      min-width: 0;
      height: 210px;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .card-head {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
    }

    h4 {
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
      white-space: nowrap;
    }

    .legend {
      display: flex;
      gap: var(--cx-space-6);
      margin-left: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .legend i {
      display: inline-block;
      width: 10px;
      height: 3px;
      margin-right: 5px;
      border-radius: 2px;
      vertical-align: middle;
    }

    cx-sensor-chart {
      flex: 1;
    }
  `,
})
export class PowerCurves {
  readonly recordId = input.required<string>();

  private readonly power = httpResource<RecordPowerResponse>(() => ({
    url: `/api/records/${encodeURIComponent(this.recordId())}/power`,
    context: silently(),
  }));

  protected readonly charts = computed(() => powerCharts(this.power.hasValue() ? this.power.value().curves : []));
}
