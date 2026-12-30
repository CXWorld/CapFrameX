import { CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { ActivatedRoute } from '@angular/router';

import { saveFile, wordsFor } from '../../core/host/save-file';
import { ErrorSurface } from '../../core/http/error-surface';
import { Capabilities } from '../../core/service/capabilities';
import { AppMode } from '../../core/shell/app-mode';
import { RecordLibrary } from '../../library/record-library';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { TabItem, Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { CaptureStatistics } from './capture-statistics';
import { PowerPanel } from './power-panel';
import { POLLING_INTERVALS, WINDOWS } from './sensor-model';
import { SensorList } from './sensor-list';
import { SensorLive } from './sensor-live';
import { SensorPicker } from './sensor-picker';
import { SensorStore } from './sensor-store';
import { SensorTable } from './sensor-table';

type SensorTab = 'live' | 'statistics' | 'selection' | 'pmd';

/**
 * The sensor view: the hardware in the context list, what it reads in the workspace.
 *
 * The store is the view's own (`providers`), so the live values are asked for when the view opens
 * and let go when it closes; with the view closed the service reads nothing for it.
 *
 * In the compact window of the Overlay app mode (`data-cx-layout="compact"`, 480 pixels wide) the
 * view has no context list (`core/shell/context-list.ts`) and no tabs: the hardware is chosen in a
 * field at the top of the workspace, as the compact Capture mockup chooses its process, and the
 * live tab follows in one column. A capture's statistics need the record library and the
 * selection of every device needs the width; both are in the full window, one click away in the
 * header.
 */
@Component({
  selector: 'cx-sensor-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CaptureStatistics,
    CdkMenu,
    CdkMenuGroup,
    CdkMenuItem,
    CdkMenuItemRadio,
    CdkMenuTrigger,
    Icon,
    PageHeader,
    PowerPanel,
    RecordLibrary,
    Segmented,
    SensorList,
    SensorLive,
    SensorPicker,
    SensorTable,
    Tabs,
    Workspace,
  ],
  providers: [SensorStore],
  host: { class: 'cx-sensor-view' },
  template: `
    <!-- The capture statistics are about a record, so while they are open the records are the list. -->
    @if (compact()) {
      <!-- A compact window has no list; the picker below folds it into the workspace. -->
    } @else if (tab() === 'statistics') {
      <cx-record-library />
    } @else {
      <cx-sensor-list />
    }

    <cx-workspace [class.compact]="compact()">
      @if (compact()) {
        <cx-sensor-picker />

        <div class="compact-bar">
          <p class="caption">{{ compactCaption() }}</p>
          <cx-segmented
            [options]="windows"
            [selected]="'' + store.windowSeconds()"
            label="Window"
            (selectedChange)="store.setWindow(+$event)"
          />
          <button
            type="button"
            class="cx-icon-button"
            aria-label="Polling and export"
            title="Polling and export"
            [cdkMenuTriggerFor]="options"
            [disabled]="!store.catalog()"
          >
            <cx-icon name="adjustments-horizontal" [size]="16" />
          </button>
        </div>

        <ng-template #options>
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
            <hr class="cx-menu-separator" />
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItem
              [cdkMenuItemDisabled]="store.counts().total === 0"
              (cdkMenuItemTriggered)="exportCsv()"
            >
              Export CSV
            </button>
          </div>
        </ng-template>

        @if (store.live() || store.counts().total > 0) {
          <cx-sensor-live />
        } @else {
          <p class="empty">{{ store.loading() ? 'Loading…' : (store.liveError() ?? 'The service is not answering.') }}</p>
        }
      } @else {
      <cx-page-header heading="Sensors" [subheading]="subheading()">
        <div class="actions">
          <button type="button" class="cx-button" [cdkMenuTriggerFor]="polling" [disabled]="!store.catalog()">
            <cx-icon name="adjustments-horizontal" [size]="15" />
            Polling
          </button>
          <button type="button" class="cx-button" [disabled]="store.counts().total === 0" (click)="exportCsv()">
            <cx-icon name="download" [size]="15" />
            Export CSV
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
        <cx-tabs [tabs]="tabs()" [selected]="tab()" label="Sensor views" (selectedChange)="open($any($event))" />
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
        @case ('statistics') {
          <cx-capture-statistics />
        }
        @case ('pmd') {
          <cx-power-panel />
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
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    /* One column of 480 pixels: the compact Capture mockup's margins and rhythm. */
    cx-workspace.compact {
      gap: var(--cx-space-4);
      padding: calc(var(--cx-pane-header) + var(--cx-space-5)) var(--cx-space-5) var(--cx-space-5);
    }

    .compact-bar {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
    }

    .caption {
      flex: 1;
      min-width: 0;
      overflow: hidden;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      text-overflow: ellipsis;
      white-space: nowrap;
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
  private readonly errors = inject(ErrorSurface);
  private readonly mode = inject(AppMode);

  /** Whether the window is the single column of a compact app mode. */
  protected readonly compact = this.mode.compact;

  protected readonly tab = signal<SensorTab>('live');
  protected readonly intervals = POLLING_INTERVALS;
  protected readonly windows: readonly SegmentedOption[] = WINDOWS.map((window) => ({ id: window.id, label: window.label }));

  /** The tabs. Where the service can speak to no power measurement device, that tab is there and says why. */
  protected readonly tabs = computed<readonly TabItem[]>(() => [
    { id: 'live', label: 'Live' },
    { id: 'statistics', label: 'Capture statistics' },
    { id: 'selection', label: 'Selection' },
    {
      id: 'pmd',
      label: 'Power (PMD)',
      disabled: !this.capabilities.available('pmd'),
      reason: this.capabilities.reason('pmd') ?? 'Not available',
    },
  ]);

  constructor() {
    // A link may name the tab to start on (`/sensor?tab=selection`, from the settings); the live
    // tab is where the view starts otherwise.
    const wanted = inject(ActivatedRoute).snapshot.queryParamMap.get('tab');

    if (wanted === 'statistics' || wanted === 'selection') {
      this.open(wanted);
    }

    // The compact window shows the live tab alone; switching to it from another tab opens that one.
    effect(() => {
      if (this.compact()) {
        untracked(() => this.open('live'));
      }
    });
  }

  /** The subheading for the compact window, where the header says the view's name. */
  protected readonly compactCaption = computed(() => {
    const catalog = this.store.catalog();

    if (!catalog || catalog.telemetry.state !== 'available') {
      return this.subheading();
    }

    const { total, logged } = this.store.counts();

    return `${this.store.live() ? `${catalog.pollingIntervalMs} ms` : 'Not polled'} · ${logged} of ${total} logged`;
  });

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

  /**
   * Opens a tab; only the live one keeps the sensors read. A tab that cannot be chosen is not
   * opened: the arrow keys of the tab row reach it as they reach every tab.
   */
  protected open(tab: SensorTab): void {
    if (this.tabs().find((item) => item.id === tab)?.disabled) {
      return;
    }

    this.tab.set(tab);
    void this.store.setLive(tab === 'live');
  }

  protected selectionRows(deviceId: string) {
    const device = this.store.devices().find((candidate) => candidate.id === deviceId);

    return device ? this.store.visibleSensors(device).map((sensor) => ({ sensor, now: null, statistics: null })) : [];
  }

  /** Saves the table as CSV. */
  protected async exportCsv(): Promise<void> {
    const stamp = new Date().toISOString().slice(0, 19).replace(/[-:]/g, '').replace('T', '-');

    const saved = await saveFile(new Blob([this.store.csv()], { type: 'text/csv;charset=utf-8' }), `capframex-sensors-${stamp}.csv`);

    if (saved.outcome === 'failed') {
      this.errors.report({ status: 0, title: `${wordsFor(saved)}.` });
    }
  }
}
