import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';

import { silently } from '../../core/http/silent';
import { POLLING_INTERVALS, SensorsResponse, pollingIntervalLabel } from '../../data-access/sensor-contracts';
import { Card } from '../../ui/card/card';
import { Icon } from '../../ui/icon/icon';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { SETTINGS_FIELD_STYLES } from './settings-fields';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * Sensors: how often they are read, and how far the choice of what captures log has moved from the
 * defaults.
 *
 * Choosing the sensors themselves stays in the sensor view, where each one shows what it reads;
 * this page says how many are logged, leads there, and puts the choice back. Reading the catalogue
 * for the counts takes no lease, so the service polls nothing because this page is open.
 */
@Component({
  selector: 'cx-sensors-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Icon, RouterLink, Segmented, SettingRow, SettingsPageHeader],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="sensors" [canReset]="!!store.defaults()?.sensors" [resettable]="!!sensors()" (resetPage)="reset()" />

    @if (sensors(); as sensors) {
      <div class="cards">
        <cx-card heading="Reading">
          <cx-setting-row
            name="Read the sensors every"
            hint="While a view shows them or a capture logs them. A shorter interval costs more processor time."
          >
            <cx-segmented
              [options]="intervals()"
              [selected]="'' + sensors.pollingIntervalMs"
              label="Polling interval"
              (selectedChange)="save({ pollingIntervalMs: +$event })"
            />
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Logged with captures">
          @if (unavailable(); as reason) {
            <p class="missing" role="note">{{ reason }}</p>
          }
          @if (counts(); as counts) {
            <cx-setting-row name="Sensors" hint="What a capture records beside its frames while Log sensors is on.">
              <span class="value">{{ counts.logged }} of {{ counts.total }}</span>
              <a class="cx-button" [routerLink]="['/sensor']" [queryParams]="{ tab: 'selection' }">
                <cx-icon name="list-details" [size]="15" />
                Choose sensors
              </a>
            </cx-setting-row>
          }
          <cx-setting-row
            name="Changed from the defaults"
            hint="A sensor nobody changed follows the service's defaults, also on hardware added later."
          >
            <span class="value">{{ changedText() }}</span>
            <button type="button" class="cx-button" [disabled]="changed() === 0 || store.saving()" (click)="resetLogged()">
              Back to the defaults
            </button>
          </cx-setting-row>
        </cx-card>
      </div>
    } @else if (store.settings()) {
      <p class="missing">This service has no sensor settings.</p>
    }
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    SETTINGS_FIELD_STYLES,
    `
    a.cx-button {
      text-decoration: none;
    }

    cx-card .missing {
      margin-bottom: var(--cx-space-4);
    }
  `,
  ],
})
export class SensorsPage {
  protected readonly store = inject(SettingsStore);

  /** The sensor section, or nothing from a service that has none. */
  protected readonly sensors = computed(() => this.store.settings()?.sensors ?? null);

  /**
   * The hardware and what is logged, for the counts. Asked again whenever the section changes,
   * which is whenever the answer may have. Silent: without it the page shows the settings alone.
   */
  private readonly catalog = httpResource<SensorsResponse>(() => {
    this.sensors();

    return { url: '/api/sensors', context: silently() };
  });

  /** The offered intervals, and the one that is set where it is none of them. */
  protected readonly intervals = computed<SegmentedOption[]>(() => {
    const current = this.sensors()?.pollingIntervalMs;
    const all = new Set<number>(POLLING_INTERVALS);

    if (current !== undefined) {
      all.add(current);
    }

    return [...all].sort((a, b) => a - b).map((interval) => ({ id: String(interval), label: pollingIntervalLabel(interval) }));
  });

  /** How many sensors there are and how many captures log; nothing while the service has not said. */
  protected readonly counts = computed(() => {
    if (!this.catalog.hasValue()) {
      return null;
    }

    const all = this.catalog.value().devices.flatMap((device) => device.sensors);

    return all.length === 0 ? null : { total: all.length, logged: all.filter((sensor) => sensor.logged).length };
  });

  /** Why sensors cannot be read here, in the service's words. */
  protected readonly unavailable = computed(() => {
    const telemetry = this.catalog.hasValue() ? this.catalog.value().telemetry : null;

    return telemetry && telemetry.state !== 'available' ? (telemetry.reason ?? 'Sensors cannot be read on this machine.') : null;
  });

  /** How many sensors the user switched away from their default. */
  protected readonly changed = computed(() => Object.keys(this.sensors()?.logged ?? {}).length);

  protected readonly changedText = computed(() => {
    const changed = this.changed();

    return changed === 0 ? 'None' : `${changed} ${changed === 1 ? 'sensor' : 'sensors'}`;
  });

  protected save(patch: { pollingIntervalMs: number }): void {
    void this.store.save({ sensors: patch }).catch(() => undefined);
  }

  protected resetLogged(): void {
    void this.store.save({ sensors: { resetLogged: true } }).catch(() => undefined);
  }

  /** The interval of a fresh installation, and every sensor on its default again. */
  protected reset(): void {
    const defaults = this.store.defaults()?.sensors;

    if (defaults) {
      void this.store.save({ sensors: { pollingIntervalMs: defaults.pollingIntervalMs, resetLogged: true } }).catch(() => undefined);
    }
  }
}
