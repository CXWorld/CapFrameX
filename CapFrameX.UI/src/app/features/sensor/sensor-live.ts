import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { SensorChart, SensorChartLine } from './sensor-chart';
import {
  ChartLineDefinition,
  POWER_LINES,
  TEMPERATURE_LINES,
  TILES,
  WINDOWS,
  formatTile,
  threadGroups,
} from './sensor-model';
import { SensorStore } from './sensor-store';
import { SensorRow, SensorTable } from './sensor-table';

/** A tile as it is drawn. */
interface Tile {
  readonly label: string;
  readonly icon: string;
  readonly color: string;
  readonly value: string;
  readonly unit: string;
  readonly available: boolean;
  readonly spark: { readonly line: string; readonly area: string } | null;
}

/** Width and height of a tile's sparkline drawing. */
const SPARK_WIDTH = 160;
const SPARK_HEIGHT = 22;

/**
 * The live tab: what the hardware reads now and over the window.
 *
 * Tiles and charts bind to well-known metrics (`gpu.temp`, `cpu.power`, ...), never to a
 * platform's sensor names, so they read the same on Windows and on Linux; the table below shows
 * the selected device's full catalogue.
 */
@Component({
  selector: 'cx-sensor-live',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, SensorChart, SensorTable],
  template: `
    <div class="tiles">
      @for (tile of tiles(); track tile.label) {
        <div class="tile" [class.empty]="!tile.available" [style.--cx-tile-spark]="tile.color">
          <p class="label"><cx-icon [name]="tile.icon" [size]="13" />{{ tile.label }}</p>
          <p class="value">
            {{ tile.value }}
            @if (tile.available) {
              <small>{{ tile.unit }}</small>
            }
          </p>
          @if (tile.spark; as spark) {
            <svg class="spark" [attr.viewBox]="'0 0 ' + sparkWidth + ' ' + sparkHeight" preserveAspectRatio="none" aria-hidden="true">
              <path class="area" [attr.d]="spark.area" />
              <path class="line" [attr.d]="spark.line" />
            </svg>
          }
        </div>
      }
    </div>

    <div class="charts">
      <section class="card">
        <div class="card-head">
          <h4>Temperatures</h4>
          <span class="legend">
            @for (line of temperatures(); track line.label) {
              <span><i [style.background]="'var(' + line.color + ')'"></i>{{ line.label }}</span>
            }
          </span>
        </div>
        @if (temperatures().length > 0) {
          <cx-sensor-chart
            [times]="store.series().times"
            [lines]="temperatures()"
            [windowSeconds]="store.windowSeconds()"
            unit="°C"
          />
        } @else {
          <p class="none">This machine reports no temperature these charts know.</p>
        }
      </section>

      <section class="card">
        <div class="card-head">
          <h4>Power</h4>
          <span class="legend">
            @for (line of power(); track line.label) {
              <span><i [style.background]="'var(' + line.color + ')'"></i>{{ line.label }}</span>
            }
          </span>
        </div>
        @if (power().length > 0) {
          <cx-sensor-chart
            [times]="store.series().times"
            [lines]="power()"
            [windowSeconds]="store.windowSeconds()"
            [zeroBased]="true"
            [fillFirst]="true"
            unit="W"
          />
        } @else {
          <p class="none">This machine reports no power reading these charts know.</p>
        }
      </section>
    </div>

    <div class="bottom">
      <section class="card threads">
        <div class="card-head">
          <h4>CPU threads</h4>
          <span class="aside">load in %</span>
        </div>
        <div class="card-body">
          @for (group of threads(); track group.label) {
            <p class="caption">{{ group.label }}</p>
            <div class="heat">
              @for (cell of group.cells; track cell.id) {
                <span [style.--p]="cell.percent" [class.hot]="cell.percent >= 45" [attr.title]="cell.name">{{ cell.text }}</span>
              }
            </div>
          } @empty {
            <p class="none">This machine reports no per-thread load.</p>
          }
        </div>
      </section>

      <section class="card table">
        <div class="card-head">
          <h4>{{ store.selectedDevice()?.name ?? 'Sensors' }}</h4>
          <span class="aside">last {{ windowLabel() }}</span>
        </div>
        <div class="card-body">
          @if (rows().length > 0) {
            <cx-sensor-table [rows]="rows()" [busy]="store.saving()" (loggedChange)="store.setLogged($event.sensor, $event.logged)" />
          } @else {
            <p class="none">No sensor matches the filter.</p>
          }
        </div>
      </section>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-height: 0;
    }

    .tiles {
      display: grid;
      flex: none;
      grid-template-columns: repeat(6, minmax(0, 1fr));
      gap: var(--cx-space-4);
    }

    .tile {
      position: relative;
      min-width: 0;
      padding: var(--cx-space-4) var(--cx-space-6) 24px;
      overflow: hidden;
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .label {
      display: flex;
      align-items: center;
      gap: 6px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
    }

    .label cx-icon {
      color: var(--cx-text-faint);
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

    .tile.empty .value {
      color: var(--cx-text-faint);
    }

    .spark {
      position: absolute;
      right: 0;
      bottom: 0;
      left: 0;
      width: 100%;
      height: 22px;
      color: var(--cx-tile-spark, var(--cx-series-1));
      opacity: 0.75;
    }

    .spark .line {
      fill: none;
      stroke: currentColor;
      stroke-width: 1.2;
      vector-effect: non-scaling-stroke;
    }

    .spark .area {
      fill: currentColor;
      opacity: 0.16;
    }

    .charts {
      display: grid;
      flex: none;
      grid-template-columns: 1fr 1fr;
      gap: var(--cx-space-4);
      height: 196px;
    }

    .card {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
      min-width: 0;
      min-height: 0;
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

    .legend,
    .aside {
      display: flex;
      flex: none;
      align-items: center;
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

    .none {
      margin: auto;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }

    .bottom {
      display: grid;
      flex: 1;
      grid-template-columns: 1fr 1.45fr;
      gap: var(--cx-space-4);
      min-height: 240px;
    }

    .card-body {
      flex: 1;
      min-height: 0;
      overflow-y: auto;
    }

    .caption {
      margin: var(--cx-space-1) 0 var(--cx-space-2);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    .heat {
      display: grid;
      grid-template-columns: repeat(8, minmax(0, 1fr));
      gap: 4px;
      margin-bottom: var(--cx-space-3);
    }

    .heat span {
      display: grid;
      place-items: center;
      height: 30px;
      border-radius: 5px;
      background: color-mix(in srgb, var(--cx-series-1) calc(var(--p) * 1%), var(--cx-bg-inset));
      color: var(--cx-text-muted);
      font-size: 10.5px;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-semibold);
    }

    .heat span.hot {
      color: #ffffff;
    }

    @media (max-width: 1100px) {
      .tiles {
        grid-template-columns: repeat(3, minmax(0, 1fr));
      }
    }

    /*
     * A narrow workspace: the two charts under each other, so each has room for its heading beside
     * its legend instead of a heading cut down to a few letters.
     */
    @container cx-workspace (max-width: 700px) {
      .charts {
        grid-template-columns: minmax(0, 1fr);
        height: auto;
      }

      .charts .card {
        height: 196px;
      }
    }

    /*
     * The compact window of the Overlay app mode: one column of 480 pixels. Three tiles to a row,
     * the charts and the cards one below the other, the chosen device's table before the thread
     * loads, and the workspace scrolls instead of every card.
     */
    :host-context([data-cx-layout='compact']) {
      flex: none;
      gap: var(--cx-space-4);
    }

    :host-context([data-cx-layout='compact']) .tiles {
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: var(--cx-space-3);
    }

    :host-context([data-cx-layout='compact']) .tile {
      padding: var(--cx-space-3) var(--cx-space-4) 24px;
    }

    :host-context([data-cx-layout='compact']) .value {
      font-size: var(--cx-text-20);
    }

    :host-context([data-cx-layout='compact']) .charts {
      grid-template-columns: minmax(0, 1fr);
      height: auto;
    }

    :host-context([data-cx-layout='compact']) .charts .card {
      height: 160px;
    }

    :host-context([data-cx-layout='compact']) .bottom {
      grid-template-columns: minmax(0, 1fr);
      flex: none;
      min-height: 0;
    }

    :host-context([data-cx-layout='compact']) .table {
      order: -1;
    }

    :host-context([data-cx-layout='compact']) .card-body {
      overflow: visible;
    }
  `,
})
export class SensorLive {
  protected readonly store = inject(SensorStore);

  protected readonly sparkWidth = SPARK_WIDTH;
  protected readonly sparkHeight = SPARK_HEIGHT;

  protected readonly windowLabel = computed(
    () => WINDOWS.find((window) => window.seconds === this.store.windowSeconds())?.label ?? `${this.store.windowSeconds()} s`,
  );

  protected readonly tiles = computed<readonly Tile[]>(() =>
    TILES.map((definition) => {
      const sensor = this.store.sensorFor(definition.metric);
      const value = sensor ? this.store.valueOf(sensor.id) : null;
      const values = sensor ? this.store.series().values.get(sensor.id) : undefined;

      return {
        label: definition.label,
        icon: definition.icon,
        color: definition.color,
        value: formatTile(value, sensor?.type ?? ''),
        unit: sensor?.unit ?? '',
        available: sensor !== null && value !== null,
        spark: values ? sparkPaths(values) : null,
      };
    }),
  );

  protected readonly temperatures = computed(() => this.lines(TEMPERATURE_LINES));
  protected readonly power = computed(() => this.lines(POWER_LINES));

  protected readonly threads = computed(() =>
    threadGroups(this.store.catalog()).map((group) => ({
      label: group.label,
      cells: group.sensors.map((sensor) => {
        const value = this.store.valueOf(sensor.id);

        return {
          id: sensor.id,
          name: sensor.name,
          percent: value === null ? 0 : Math.max(0, Math.min(100, Math.round(value))),
          text: value === null ? '—' : String(Math.round(value)),
        };
      }),
    })),
  );

  protected readonly rows = computed<readonly SensorRow[]>(() => {
    const device = this.store.selectedDevice();

    return device
      ? this.store.visibleSensors(device).map((sensor) => ({
          sensor,
          now: this.store.valueOf(sensor.id),
          statistics: this.store.statisticsOf(sensor.id),
        }))
      : [];
  });

  /** The lines of a chart that this machine has a sensor for. */
  private lines(definitions: readonly ChartLineDefinition[]): SensorChartLine[] {
    const series = this.store.series();

    return definitions.flatMap((definition) => {
      const sensor = this.store.sensorFor(definition.metric);

      return sensor
        ? [{ label: definition.label, color: definition.color, values: series.values.get(sensor.id) ?? [] }]
        : [];
    });
  }
}

/** A tile's sparkline: the line, and the area under it, over the values the window holds. */
export function sparkPaths(values: readonly (number | null)[]): { line: string; area: string } | null {
  const points = values.map((value, index) => ({ value, index })).filter((point) => point.value !== null) as {
    value: number;
    index: number;
  }[];

  if (points.length < 2) {
    return null;
  }

  const low = Math.min(...points.map((point) => point.value));
  const high = Math.max(...points.map((point) => point.value));
  const span = high - low;
  const step = SPARK_WIDTH / Math.max(values.length - 1, 1);
  const y = (value: number) => (span === 0 ? SPARK_HEIGHT / 2 : SPARK_HEIGHT - 2 - ((value - low) / span) * (SPARK_HEIGHT - 4));
  const line = points.map((point, index) => `${index === 0 ? 'M' : 'L'}${(point.index * step).toFixed(1)},${y(point.value).toFixed(1)}`).join(' ');
  const first = (points[0].index * step).toFixed(1);
  const last = (points[points.length - 1].index * step).toFixed(1);

  return { line, area: `${line} L${last},${SPARK_HEIGHT} L${first},${SPARK_HEIGHT} Z` };
}
