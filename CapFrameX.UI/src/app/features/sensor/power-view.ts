import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { PowerStatisticsDto } from '../../data-access/power';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { Switch } from '../../ui/switch/switch';
import { Workspace } from '../../ui/workspace/workspace';
import { POWERS, powerNumber } from './power-model';
import { PowerStore } from './power-store';
import { SensorChart, SensorChartLine } from './sensor-chart';
import { WINDOWS } from './sensor-model';

/**
 * The power view: a device between the power supply and the PC measures what the parts really take, beside what their own sensors say.
 *
 * Start and stop are the device's, not the view's: it goes on when the view is closed, so that captures can take it in. What was measured
 * with a capture is in the sensor view, under Capture statistics.
 *
 * It has no context list: there is one device, and it is chosen here.
 */
@Component({
  selector: 'cx-power-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, PageHeader, Segmented, SensorChart, Switch, Workspace],
  providers: [PowerStore],
  host: { class: 'cx-power-view' },
  template: `
    <cx-workspace>
    <cx-page-header heading="Power (PMD)" subheading="Measured between the power supply and the PC" />

    <section class="card device" aria-label="Power measurement device">
      <div class="controls">
        <label class="field">
          <span>Device</span>
          <select aria-label="Device" [disabled]="locked()" (change)="store.chooseMeter($any($event.target).value)">
            @for (meter of store.status()?.meters; track meter.id) {
              <option [value]="meter.id" [selected]="meter.id === store.meter()?.id">{{ meter.name }}</option>
            }
          </select>
        </label>
        @if (store.meter()?.needsPort) {
          <label class="field">
            <span>Serial port</span>
            <select aria-label="Serial port" [disabled]="locked() || ports().length === 0" (change)="store.choosePort($any($event.target).value)">
              @if (store.port() === null) {
                <option value="" selected disabled>{{ ports().length === 0 ? 'None found' : 'Choose…' }}</option>
              }
              @for (port of ports(); track port) {
                <option [value]="port" [selected]="port === store.port()">{{ port }}</option>
              }
            </select>
          </label>
        }
        <label class="field">
          <span>A reading every</span>
          <select aria-label="A reading every" [disabled]="locked()" (change)="store.set({ sampleMs: +$any($event.target).value })">
            @for (sample of store.meter()?.sampleMs; track sample) {
              <option [value]="sample" [selected]="sample === store.sampleMs()">{{ sample }} ms</option>
            }
          </select>
        </label>
        <button
          type="button"
          class="cx-icon-button"
          aria-label="Look for devices again"
          title="Look for devices again"
          [disabled]="locked()"
          (click)="store.look()"
        >
          <cx-icon name="refresh" [size]="16" />
        </button>
        @if (store.measuring()) {
          <button type="button" class="cx-button" [disabled]="store.busy()" (click)="store.stop()">Stop</button>
        } @else {
          <button type="button" class="cx-button primary" [disabled]="store.busy() || store.obstacle() !== null" (click)="store.start()">
            {{ store.busy() ? 'Starting…' : 'Start' }}
          </button>
        }
        <p class="state" role="status">{{ state() }}</p>
      </div>

      @if (store.problem(); as problem) {
        <p class="problem" role="alert">{{ problem }}</p>
      }

      @if (store.options(); as options) {
        <div class="options">
          <span class="option">
            <cx-switch label="Log power with captures" [checked]="options.logWithCaptures" (checkedChange)="store.set({ logWithCaptures: $event })" />
            Log power with captures
          </span>
          <span class="option">
            <cx-switch label="Start with CapFrameX" [checked]="options.automatic" (checkedChange)="store.set({ automatic: $event })" />
            Start with CapFrameX
          </span>
        </div>
      }
    </section>

    @if (store.readings(); as readings) {
      <div class="tiles">
        @for (tile of tiles(); track tile.label) {
          <div class="tile">
            <p class="label"><i [style.background]="'var(' + tile.color + ')'"></i>{{ tile.label }}</p>
            <p class="value">
              {{ tile.now }}
              @if (tile.now !== '—') {
                <small>W</small>
              }
            </p>
            <p class="range">{{ tile.range }}</p>
          </div>
        }
      </div>

      <section class="card chart">
        <div class="card-head">
          <h4>Measured power</h4>
          <span class="legend">
            @for (line of lines(); track line.label) {
              <span><i [style.background]="'var(' + line.color + ')'"></i>{{ line.label }}</span>
            }
          </span>
          <cx-segmented
            [options]="windows"
            [selected]="'' + store.windowSeconds()"
            label="Window"
            (selectedChange)="store.windowSeconds.set(+$event)"
          />
        </div>
        <cx-sensor-chart [times]="readings.times" [lines]="lines()" [windowSeconds]="store.windowSeconds()" [zeroBased]="true" unit="W" />
      </section>

      @if (readings.rails.length > 0) {
        <section class="card">
          <div class="card-head"><h4>Lines of the power supply</h4></div>
          <table class="cx-table">
            <thead>
              <tr>
                <th scope="col">Line</th>
                <th scope="col" class="num">Voltage</th>
                <th scope="col" class="num">Current</th>
                <th scope="col" class="num">Power</th>
              </tr>
            </thead>
            <tbody>
              @for (rail of readings.rails; track rail.name) {
                <tr>
                  <td>{{ rail.name }}</td>
                  <td class="num">{{ number(rail.volts, 2, 'V') }}</td>
                  <td class="num">{{ number(rail.amperes, 2, 'A') }}</td>
                  <td class="num">{{ number(rail.watts, 1, 'W') }}</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }
    } @else {
      <p class="empty">
        A device between the power supply and the PC measures what the graphics card, the processor and the whole PC take. Connect it and start.
      </p>
    }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .card {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-3);
      min-width: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .device {
      gap: var(--cx-space-4);
    }

    .controls {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-end;
      gap: var(--cx-space-3) var(--cx-space-4);
    }

    .field {
      display: flex;
      flex-direction: column;
      gap: 4px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    /* A port is COM3 on Windows, and says on Linux what is connected to it. */
    .field select {
      min-width: 118px;
      max-width: 360px;
      text-overflow: ellipsis;
    }

    .state {
      margin-left: auto;
      align-self: center;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      font-variant-numeric: tabular-nums;
    }

    .problem {
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
    }

    .options {
      display: flex;
      flex-wrap: wrap;
      gap: var(--cx-space-3) var(--cx-space-6);
    }

    .option {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-3);
      font-size: var(--cx-text-12);
    }

    .tiles {
      display: grid;
      flex: none;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: var(--cx-space-4);
    }

    .tile {
      min-width: 0;
      padding: var(--cx-space-4) var(--cx-space-6);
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
      display: flex;
      align-items: baseline;
      gap: 4px;
      margin-top: 2px;
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-weight: var(--cx-value-weight);
      font-variant-numeric: tabular-nums;
      letter-spacing: -0.02em;
      line-height: 1.2;
    }

    .value small {
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }

    .range {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      font-variant-numeric: tabular-nums;
    }

    .chart {
      height: 260px;
    }

    .card-head {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-5);
      min-height: 18px;
    }

    h4 {
      overflow: hidden;
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-overflow: ellipsis;
      text-transform: var(--cx-heading-transform);
      white-space: nowrap;
    }

    .legend {
      display: flex;
      flex: none;
      gap: var(--cx-space-6);
      margin-left: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .legend i,
    .label i {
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

    .empty {
      margin: auto;
      max-width: 460px;
      color: var(--cx-text-faint);
      text-align: center;
    }
  `,
})
export class PowerView {
  protected readonly store = inject(PowerStore);
  protected readonly windows: readonly SegmentedOption[] = WINDOWS.map((window) => ({ id: window.id, label: window.label }));
  protected readonly number = powerNumber;

  /** Device, port and time are of the measurement that runs; another begins with a stop. */
  protected readonly locked = computed(() => this.store.busy() || this.store.measuring());

  protected readonly ports = computed(() => this.store.meter()?.ports ?? []);

  /** Where the measurement stands, in one line. */
  protected readonly state = computed(() => {
    const status = this.store.status();

    if (this.store.measuring()) {
      const readings = this.store.readings();
      const rate = readings?.deviceRate ?? status?.deviceRate;
      const lost = readings?.lost ?? status?.lost;

      return [
        `Measuring${status?.port ? ` at ${status.port}` : ''}`,
        ...(rate ? [`${rate} packets/s`] : []),
        ...(lost ? [`${lost} lost`] : []),
      ].join(' · ');
    }

    return this.store.busy() ? '' : (this.store.obstacle() ?? 'Not measuring');
  });

  protected readonly lines = computed<readonly SensorChartLine[]>(() => {
    const readings = this.store.readings();

    return POWERS.map((power) => ({ label: power.label, color: power.color, values: readings?.[power.key] ?? [] }));
  });

  protected readonly tiles = computed(() => {
    const readings = this.store.readings();
    const measuring = this.store.measuring();

    return POWERS.map((power) => {
      const statistics: PowerStatisticsDto = readings?.[`${power.key}Statistics`] ?? {};

      return {
        label: `${power.label} power`,
        color: power.color,
        now: powerNumber(measuring ? statistics.now : null, 1),
        range:
          statistics.average === null || statistics.average === undefined
            ? 'No reading yet'
            : `min ${powerNumber(statistics.minimum, 1)} · avg ${powerNumber(statistics.average, 1)} · max ${powerNumber(statistics.maximum, 1)}`,
      };
    });
  });
}
