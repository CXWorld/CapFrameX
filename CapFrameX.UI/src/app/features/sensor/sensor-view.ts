import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';

import { Capabilities } from '../../core/service/capabilities';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { TabItem, Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { POLLING_INTERVALS, WINDOWS } from './sensor-model';
import { SensorList } from './sensor-list';
import { SensorLive } from './sensor-live';
import { SensorStore } from './sensor-store';
import { SensorTable } from './sensor-table';

type SensorTab = 'live' | 'selection' | 'pmd';

/**
 * The sensor view: the hardware in the context list, what it reads in the workspace.
 *
 * The store is the view's own (`providers`), so the live values are asked for when the view opens
 * and let go when it closes; with the view closed the service reads nothing for it.
 */
@Component({
  selector: 'cx-sensor-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CdkMenu,
    CdkMenuGroup,
    CdkMenuItemRadio,
    CdkMenuTrigger,
    Icon,
    PageHeader,
    Segmented,
    SensorList,
    SensorLive,
    SensorTable,
    Tabs,
    Workspace,
  ],
  providers: [SensorStore],
  host: { class: 'cx-sensor-view' },
  template: `
    <cx-sensor-list />

    <cx-workspace>
      <cx-page-header heading="Sensors" [subheading]="subheading()">
        <div class="actions">
          <button type="button" class="cx-button" [cdkMenuTriggerFor]="polling" [disabled]="!store.catalog()">
            <cx-icon name="adjustments-horizontal" [size]="15" />
            Polling
          </button>
        </div>
      </cx-page-header>

      <ng-template #polling>
        <div class="cx-menu" cdkMenu>
          <div class="cx-menu-label">Read the sensors every</div>
          <div cdkMenuGroup>
            @for (interval of intervals; track interval) {
              <button
                type="button"
                class="cx-menu-item"
                cdkMenuItemRadio
                [cdkMenuItemChecked]="store.catalog()?.pollingIntervalMs === interval"
                (cdkMenuItemTriggered)="store.setPollingInterval(interval)"
              >
                {{ interval < 1000 ? interval + ' ms' : interval / 1000 + ' s' }}
              </button>
            }
          </div>
        </div>
      </ng-template>

      <div class="tab-row">
        <cx-tabs [tabs]="tabs()" [selected]="tab()" label="Sensor views" (selectedChange)="tab.set($any($event))" />
        @if (tab() === 'live') {
          <cx-segmented
            [options]="windows"
            [selected]="'' + store.windowSeconds()"
            label="Window"
            (selectedChange)="store.setWindow(+$event)"
          />
        }
      </div>

      @switch (tab()) {
        @case ('live') {
          @if (store.live() || store.counts().total > 0) {
            <cx-sensor-live />
          } @else {
            <p class="empty">{{ store.loading() ? 'Loading…' : (store.liveError() ?? 'The service is not answering.') }}</p>
          }
        }
        @case ('selection') {
          <div class="selection">
            <div class="selection-head">
              <p>
                What captures log, by device. A sensor the service names as a default is logged until you change it.
              </p>
              <button type="button" class="cx-button" [disabled]="store.saving()" (click)="store.resetLogged()">
                Back to the defaults
              </button>
            </div>
            @for (device of store.devices(); track device.id) {
              <section class="card">
                <h4>{{ device.name }}</h4>
                <cx-sensor-table
                  mode="selection"
                  [rows]="selectionRows(device.id)"
                  [busy]="store.saving()"
                  (loggedChange)="store.setLogged($event.sensor, $event.logged)"
                />
              </section>
            } @empty {
              <p class="empty">No sensor matches the filter.</p>
            }
          </div>
        }
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .actions {
      display: flex;
      flex: none;
      gap: var(--cx-space-3);
    }

    .tab-row {
      display: flex;
      flex: none;
      align-items: flex-end;
      gap: var(--cx-space-5);
    }

    .tab-row cx-tabs {
      flex: 1;
      min-width: 0;
    }

    .tab-row cx-segmented {
      margin-bottom: 3px;
    }

    .empty {
      margin: auto;
      max-width: 420px;
      color: var(--cx-text-faint);
      text-align: center;
    }

    .selection {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
    }

    .selection-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: var(--cx-space-5);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .card {
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    h4 {
      margin-bottom: var(--cx-space-3);
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }
  `,
})
export class SensorView {
  protected readonly store = inject(SensorStore);
  private readonly capabilities = inject(Capabilities);

  protected readonly tab = signal<SensorTab>('live');
  protected readonly intervals = POLLING_INTERVALS;
  protected readonly windows: readonly SegmentedOption[] = WINDOWS.map((window) => ({ id: window.id, label: window.label }));

  /**
   * The tabs. Power from a measurement device is a later milestone; its tab is there, and says
   * what the service says about it.
   */
  protected readonly tabs = computed<readonly TabItem[]>(() => [
    { id: 'live', label: 'Live' },
    { id: 'selection', label: 'Selection' },
    {
      id: 'pmd',
      label: 'Power (PMD)',
      disabled: !this.capabilities.available('pmd'),
      reason: this.capabilities.reason('pmd') ?? 'Not available',
    },
  ]);

  protected readonly subheading = computed(() => {
    const catalog = this.store.catalog();

    if (!catalog) {
      return this.store.loading() ? '' : 'The service is not answering.';
    }

    if (catalog.telemetry.state !== 'available') {
      return catalog.telemetry.reason ?? 'Sensors cannot be read on this machine.';
    }

    const { total, logged } = this.store.counts();
    const polled = this.store.live() ? `Polled every ${catalog.pollingIntervalMs} ms` : 'Not polled';

    return `${polled} · ${logged} of ${total} logged with captures`;
  });

  protected selectionRows(deviceId: string) {
    const device = this.store.devices().find((candidate) => candidate.id === deviceId);

    return device ? this.store.visibleSensors(device).map((sensor) => ({ sensor, now: null, statistics: null })) : [];
  }
}
