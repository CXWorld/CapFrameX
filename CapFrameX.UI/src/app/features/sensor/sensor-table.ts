import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

import { SensorDto } from '../../data-access/sensor-contracts';
import { SensorStatistics, formatValue } from './sensor-model';

/** One row: a sensor and what it read. */
export interface SensorRow {
  readonly sensor: SensorDto;
  readonly now: number | null;
  readonly statistics: SensorStatistics | null;
}

/**
 * Sensors as a table: now, minimum, average and maximum, and whether captures log them.
 *
 * The values are formatted to the decimals CapFrameX 1.x reports each kind of reading with, and the
 * unit goes with the current value only, as in the mockup, so the columns of numbers stay narrow.
 */
@Component({
  selector: 'cx-sensor-table',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <table class="cx-table" [class.live]="mode() === 'live'">
      <thead>
        <tr>
          <th scope="col">Sensor</th>
          @switch (mode()) {
            @case ('live') {
              <th scope="col" class="num">Now</th>
              <th scope="col" class="num">Min</th>
              <th scope="col" class="num">Avg</th>
              <th scope="col" class="num">Max</th>
            }
            @case ('statistics') {
              <th scope="col" class="num">Min</th>
              <th scope="col" class="num">Avg</th>
              <th scope="col" class="num">Max</th>
              <th scope="col">Unit</th>
            }
            @case ('selection') {
              <th scope="col">Reads</th>
              <th scope="col">Unit</th>
              <th scope="col">Default</th>
            }
          }
          @if (mode() !== 'statistics') {
            <th scope="col" class="log">Log</th>
          }
        </tr>
      </thead>
      <tbody>
        @for (row of rows(); track row.sensor.id) {
          <tr [attr.data-sensor-id]="row.sensor.id">
            <td class="name" [attr.title]="row.sensor.name">{{ row.sensor.name }}</td>
            @switch (mode()) {
              @case ('live') {
                <td class="num now">
                  {{ format(row.now, row.sensor.type) }}
                  @if (row.now !== null) {
                    <span class="unit">{{ row.sensor.unit }}</span>
                  }
                </td>
                <td class="num">{{ format(row.statistics?.minimum, row.sensor.type) }}</td>
                <td class="num">{{ format(row.statistics?.average, row.sensor.type) }}</td>
                <td class="num">{{ format(row.statistics?.maximum, row.sensor.type) }}</td>
              }
              @case ('statistics') {
                <td class="num">{{ format(row.statistics?.minimum, row.sensor.type) }}</td>
                <td class="num">{{ format(row.statistics?.average, row.sensor.type) }}</td>
                <td class="num">{{ format(row.statistics?.maximum, row.sensor.type) }}</td>
                <td class="muted">{{ row.sensor.unit }}</td>
              }
              @case ('selection') {
                <td class="muted">{{ row.sensor.type }}</td>
                <td class="muted">{{ row.sensor.unit }}</td>
                <td class="muted">{{ row.sensor.loggedByDefault ? 'logged' : '—' }}</td>
              }
            }
            @if (mode() !== 'statistics') {
              <td class="log">
                <button
                  type="button"
                  role="checkbox"
                  class="check"
                  [attr.aria-checked]="row.sensor.logged"
                  [attr.aria-label]="'Log ' + row.sensor.name + ' with captures'"
                  [disabled]="busy()"
                  (click)="loggedChange.emit({ sensor: row.sensor, logged: !row.sensor.logged })"
                ></button>
              </td>
            }
          </tr>
        }
      </tbody>
    </table>
  `,
  styles: `
    :host {
      display: block;
    }

    .name {
      max-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      width: 100%;
    }

    th,
    td {
      white-space: nowrap;
    }

    .now {
      font-weight: var(--cx-weight-semibold);
    }

    /*
     * Wide enough for a clock with its unit, so the columns do not move when a number gains or
     * loses a digit.
     */
    .live .num {
      min-width: 62px;
    }

    .live .now {
      min-width: 88px;
    }

    .unit {
      margin-left: 3px;
      font-weight: var(--cx-weight-normal);
    }

    .muted {
      color: var(--cx-text-muted);
    }

    .log {
      width: 1%;
      text-align: center;
    }

    /* A check box drawn like the mockup's, as a button with the checkbox role. */
    .check {
      display: inline-grid;
      place-items: center;
      width: 15px;
      height: 15px;
      padding: 0;
      border: 1.5px solid var(--cx-line-strong);
      border-radius: 4px;
      background: transparent;
      vertical-align: middle;
      cursor: pointer;
    }

    .check[aria-checked='true'] {
      border-color: var(--cx-accent);
      background: var(--cx-accent);
    }

    .check[aria-checked='true']::after {
      width: 7px;
      height: 4px;
      border: solid var(--cx-on-accent);
      border-width: 0 0 1.6px 1.6px;
      transform: translateY(-1px) rotate(-45deg);
      content: '';
    }

    .check:disabled {
      cursor: default;
      opacity: 0.6;
    }

    :host-context([data-cx-skin='gnome']) .check {
      border-radius: 5px;
    }

    :host-context([data-cx-skin='kde']) .check {
      border-radius: 3px;
    }
  `,
})
export class SensorTable {
  readonly rows = input.required<readonly SensorRow[]>();

  /**
   * What the table is for: live values with their statistics, a capture's statistics (no current
   * value, nothing to switch), or choosing what captures log.
   */
  readonly mode = input<'live' | 'statistics' | 'selection'>('live');

  /** Whether a change of the selection is on its way. */
  readonly busy = input(false);

  readonly loggedChange = output<{ sensor: SensorDto; logged: boolean }>();

  protected format(value: number | null | undefined, type: string): string {
    return formatValue(value, type);
  }
}
