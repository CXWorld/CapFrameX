import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Capabilities } from '../../core/service/capabilities';
import { SensorDeviceDto } from '../../data-access/sensor-contracts';
import { Icon } from '../../ui/icon/icon';
import { SearchField } from '../../ui/search-field/search-field';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { Switch } from '../../ui/switch/switch';
import { loggedCount } from './sensor-model';
import { deviceMeta, externalSources, hardwareIcon } from './sensor-labels';
import { SensorFilter, SensorStore } from './sensor-store';

/**
 * The context list of the sensor view: the hardware, how many sensors each has and how many are
 * logged, and the sources beside it.
 *
 * The external sources are what the service's capabilities say: one this machine cannot offer
 * stays in the list, dimmed, with the service's reason (UI plan 6.3), so nothing differs between
 * platforms in silence.
 */
@Component({
  selector: 'cx-sensor-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, SearchField, Segmented, Switch],
  host: { class: 'cx-sensor-list' },
  template: `
    <header>
      <h2>
        Sensors
        @if (store.counts().total > 0) {
          <span class="count">{{ store.counts().total }}</span>
        }
      </h2>
      <button type="button" class="cx-icon-button" title="Refresh the hardware list" aria-label="Refresh the hardware list" (click)="store.refresh()">
        <cx-icon name="refresh" [size]="15" />
      </button>
    </header>

    <cx-search-field [(value)]="store.search" placeholder="Filter sensors" />

    <cx-segmented
      [stretch]="true"
      [options]="filters"
      [selected]="store.filter()"
      label="Which sensors"
      (selectedChange)="store.filter.set($any($event))"
    />

    <div class="scroll">
      <p class="section">Hardware</p>

      @if (store.loading()) {
        <p class="note">Loading…</p>
      } @else if (store.devices().length === 0) {
        <p class="note">{{ emptyNote() }}</p>
      } @else {
        <!-- A button to open a device and its switch side by side, not one inside the other: a
             control inside a list option is one a screen reader cannot reach as such. -->
        <ul class="items" aria-label="Hardware">
          @for (device of store.devices(); track device.id) {
            <li class="item device" [class.selected]="device.id === store.selectedDevice()?.id">
              <button
                type="button"
                class="open"
                [attr.aria-current]="device.id === store.selectedDevice()?.id ? 'true' : null"
                [attr.title]="device.name"
                (click)="store.select(device.id)"
              >
                <span class="lead"><cx-icon [name]="icon(device.kind)" [size]="15" /></span>
                <b class="name">{{ device.name }}</b>
                <span class="meta">{{ meta(device) }}</span>
              </button>
              <cx-switch
                [checked]="logged(device) > 0"
                [label]="'Log ' + device.name + ' with captures'"
                [disabled]="store.saving()"
                (checkedChange)="store.setDeviceLogged(device, $event)"
              />
            </li>
          }
        </ul>
      }

      <p class="section">External sources</p>
      <ul class="items" aria-label="External sources">
        @for (source of sources(); track source.id) {
          <li class="item source" [class.dim]="!source.available" [attr.title]="source.note">
            <span class="lead"><cx-icon [name]="source.icon" [size]="15" /></span>
            <b class="name">{{ source.name }}</b>
            @if (!source.available) {
              <span class="badge">n/a</span>
            }
            <span class="meta">{{ source.note }}</span>
          </li>
        }
      </ul>
    </div>

    <footer>
      <span class="source">{{ store.catalog()?.source ?? '' }}</span>
      @if (store.catalog(); as catalog) {
        <span>{{ catalog.pollingIntervalMs }} ms</span>
      }
    </footer>
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-3);
      width: var(--cx-list-width);
      padding: var(--cx-list-top) var(--cx-space-4) 0;
      border-right: 1px solid var(--cx-line);
      background: var(--cx-bg-panel);
      overflow: hidden;
    }

    header {
      display: flex;
      flex: none;
      align-items: center;
      justify-content: space-between;
      height: var(--cx-list-header);
      padding-left: var(--cx-space-2);
    }

    h2 {
      display: flex;
      align-items: center;
      gap: 7px;
      font-size: var(--cx-text-13);
      font-weight: var(--cx-heading-weight);
    }

    .count,
    .badge {
      padding: 1px 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
    }

    .badge {
      padding: 2px 6px;
      border-radius: 5px;
      font-size: 10.5px;
      font-weight: var(--cx-weight-semibold);
    }

    .scroll {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-1);
      min-height: 0;
      overflow-y: auto;
    }

    .section {
      padding: var(--cx-space-3) var(--cx-space-2) var(--cx-space-1);
      color: var(--cx-text-faint);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .note {
      padding: var(--cx-space-1) var(--cx-space-2) var(--cx-space-3);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.5;
    }

    .items {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-1);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .item {
      display: grid;
      grid-template-columns: 30px minmax(0, 1fr) auto;
      align-items: center;
      gap: 1px var(--cx-space-4);
      padding: 7px var(--cx-space-4);
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
    }

    /* A device: the button that opens it fills the row up to the switch. */
    .item.device {
      grid-template-columns: minmax(0, 1fr) auto;
      padding: 0 var(--cx-space-4) 0 0;
    }

    .item.device:hover {
      background: var(--cx-hover);
    }

    .open {
      display: grid;
      grid-template-columns: 30px minmax(0, 1fr);
      align-items: center;
      gap: 1px var(--cx-space-4);
      min-width: 0;
      padding: 7px 0 7px var(--cx-space-4);
      border: 0;
      border-radius: var(--cx-item-radius);
      background: transparent;
      color: inherit;
      font: inherit;
      text-align: left;
      cursor: pointer;
    }

    .item.selected {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .item.dim {
      opacity: 0.5;
    }

    .lead {
      display: grid;
      grid-row: span 2;
      place-items: center;
      width: 30px;
      height: 30px;
      border-radius: 7px;
      background: var(--cx-hover-strong);
      color: var(--cx-text-muted);
    }

    .name {
      overflow: hidden;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .meta {
      grid-column: 2 / -1;
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .item.selected .meta {
      color: var(--cx-text-muted);
    }

    footer {
      display: flex;
      flex: none;
      justify-content: space-between;
      gap: var(--cx-space-3);
      margin: 0 calc(-1 * var(--cx-space-4));
      padding: var(--cx-space-3) var(--cx-space-7) 9px;
      border-top: 1px solid var(--cx-line);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.4;
    }

    .source {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    :host-context([data-cx-skin='gnome']) footer {
      border-top: 0;
    }
  `,
})
export class SensorList {
  protected readonly store = inject(SensorStore);
  private readonly capabilities = inject(Capabilities);

  protected readonly filters: readonly SegmentedOption[] = [
    { id: 'all' satisfies SensorFilter, label: 'All' },
    { id: 'logged' satisfies SensorFilter, label: 'Logged' },
  ];

  /** PMD and HWiNFO, as the service's capabilities describe them. */
  protected readonly sources = computed(() => externalSources(this.capabilities));

  protected readonly emptyNote = computed(() => {
    const catalog = this.store.catalog();

    if (!catalog) {
      return 'The service is not answering.';
    }

    if (catalog.telemetry.state !== 'available') {
      return catalog.telemetry.reason ?? 'Sensors cannot be read on this machine.';
    }

    return this.store.search() || this.store.filter() === 'logged' ? 'No sensor matches the filter.' : 'No hardware found.';
  });

  protected icon(kind: string): string {
    return hardwareIcon(kind);
  }

  protected logged(device: SensorDeviceDto): number {
    return loggedCount(device);
  }

  protected meta(device: SensorDeviceDto): string {
    return deviceMeta(device);
  }
}
