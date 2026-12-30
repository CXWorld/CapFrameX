import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { RecordSensorDeviceDto, RecordSensorsResponse } from '../../data-access/sensor-contracts';
import { NO_CAPTURES_YET } from '../../library/no-captures';
import { RecordLibraryStore } from '../../library/record-library-store';
import { PowerCurves } from './power-curves';
import { SensorRow, SensorTable } from './sensor-table';

/**
 * The capture statistics tab: what the sensors read during the capture chosen in the record
 * library - minimum, average and maximum over all its runs, as CapFrameX 1.x reports them.
 *
 * Read from the capture file by the service, so it needs no live sensors and works for a capture
 * made on another machine.
 */
@Component({
  selector: 'cx-capture-statistics',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PowerCurves, SensorTable],
  template: `
    @if (library.empty()) {
      <p class="empty">{{ noCaptures }}</p>
    } @else if (!library.selected()) {
      <p class="empty">Select a capture to see what its sensors read.</p>
    } @else if (statistics.isLoading()) {
      <p class="empty">Loading…</p>
    } @else if (statistics.error()) {
      <p class="empty">The service could not read this capture's sensors.</p>
    } @else if (devices().length === 0) {
      <p class="empty">This capture logged no sensors.</p>
    } @else {
      <p class="lead">
        {{ title() }} · {{ runs() }} · over the whole capture
      </p>
      @if (measuredId(); as id) {
        <cx-power-curves [recordId]="id" />
      }
      <div class="cards">
        @for (device of devices(); track device.id) {
          <section class="card">
            <h4>{{ device.name }}</h4>
            <cx-sensor-table mode="statistics" [rows]="rows(device)" />
          </section>
        }
      </div>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-height: 0;
    }

    .lead {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .cards {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(380px, 1fr));
      align-items: start;
      gap: var(--cx-space-4);
    }

    .card {
      min-width: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    h4 {
      margin-bottom: var(--cx-space-3);
      overflow: hidden;
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-overflow: ellipsis;
      text-transform: var(--cx-heading-transform);
      white-space: nowrap;
    }

    .empty {
      margin: auto;
      color: var(--cx-text-faint);
    }
  `,
})
export class CaptureStatistics {
  protected readonly library = inject(RecordLibraryStore);
  protected readonly noCaptures = NO_CAPTURES_YET;

  protected readonly statistics = httpResource<RecordSensorsResponse>(() => {
    const id = this.library.selectedId();

    return id === null ? undefined : `/api/records/${encodeURIComponent(id)}/sensors`;
  });

  protected readonly devices = computed<readonly RecordSensorDeviceDto[]>(() =>
    this.statistics.hasValue() ? this.statistics.value().devices : [],
  );

  /** The capture, where a power measurement device was connected during it: only then there are curves to ask for. */
  protected readonly measuredId = computed(() => (this.devices().some((device) => device.id === '/pmd') ? this.library.selectedId() : null));

  protected readonly title = computed(() => {
    const record = this.library.selected();

    return record ? record.gameName || record.name : '';
  });

  protected readonly runs = computed(() => {
    const count = this.statistics.hasValue() ? this.statistics.value().runCount : 0;

    return `${count} run${count === 1 ? '' : 's'}`;
  });

  protected rows(device: RecordSensorDeviceDto): SensorRow[] {
    return device.sensors.map((sensor) => ({
      sensor: {
        id: sensor.id,
        name: sensor.name,
        type: sensor.type,
        unit: sensor.unit,
        metricKey: null,
        logged: false,
        loggedByDefault: false,
      },
      now: null,
      statistics: { minimum: sensor.minimum, average: sensor.average, maximum: sensor.maximum },
    }));
  }
}
