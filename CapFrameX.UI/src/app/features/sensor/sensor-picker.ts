import { CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Capabilities } from '../../core/service/capabilities';
import { Icon } from '../../ui/icon/icon';
import { deviceMeta, externalSources, hardwareIcon, hardwareKind } from './sensor-labels';
import { SensorFilter, SensorStore } from './sensor-store';

/**
 * The context list of the sensor view, folded into one field for the compact window.
 *
 * A compact window has no room for a list beside the workspace (`core/shell/context-list.ts`), so
 * the choice moves into a field at the top of it, as the compact Capture mockup's process picker
 * does: the chosen device with its kind and its counts, and a menu with every device, the filter
 * and the external sources - those with the service's reason where they are not available, as the
 * list shows them.
 */
@Component({
  selector: 'cx-sensor-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger, Icon],
  template: `
    <button
      type="button"
      class="field"
      [cdkMenuTriggerFor]="menu"
      [disabled]="store.devices().length === 0"
    >
      <cx-icon [name]="icon()" [size]="16" />
      <!-- Said, not shown: the name a screen reader reads has to contain what is written. -->
      <span class="cx-visually-hidden">Hardware:</span>
      <b class="name">{{ device()?.name ?? empty() }}</b>
      @if (device(); as chosen) {
        <span class="badge">{{ kind(chosen.kind) }}</span>
        <span class="end">{{ counts() }}</span>
      }
      <cx-icon class="chevron" name="chevron-down" [size]="14" />
    </button>

    <ng-template #menu>
      <div class="cx-menu sensor-menu" cdkMenu>
        <div class="cx-menu-label">Hardware</div>
        <div cdkMenuGroup>
          @for (item of store.devices(); track item.id) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="item.id === device()?.id"
              (cdkMenuItemTriggered)="store.select(item.id)"
            >
              <span class="entry">
                <span>{{ item.name }}</span>
                <span class="meta">{{ meta(item) }}</span>
              </span>
            </button>
          }
        </div>

        <hr class="cx-menu-separator" />
        <div class="cx-menu-label">Show</div>
        <div cdkMenuGroup>
          @for (option of filters; track option.id) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="store.filter() === option.id"
              (cdkMenuItemTriggered)="store.filter.set(option.id)"
            >
              {{ option.label }}
            </button>
          }
        </div>

        <hr class="cx-menu-separator" />
        <div class="cx-menu-label">External sources</div>
        <!-- What there is, not a choice: this window has no tab to open for one. -->
        @for (source of sources(); track source.id) {
          <button type="button" class="cx-menu-item" cdkMenuItem [cdkMenuItemDisabled]="true">
            <span class="entry">
              <span>{{ source.name }}</span>
              <span class="meta">{{ source.note }}</span>
            </span>
          </button>
        }
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: block;
      flex: none;
    }

    /* The compact Capture mockup's picker: a field as tall as a large button. */
    .field {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      width: 100%;
      height: 36px;
      padding: 0 var(--cx-space-4);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      text-align: left;
      cursor: pointer;
    }

    .field:disabled {
      color: var(--cx-text-faint);
      cursor: default;
    }

    .field > cx-icon {
      flex: none;
      color: var(--cx-text-muted);
    }

    .name {
      min-width: 0;
      overflow: hidden;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .badge {
      flex: none;
      padding: 1px 6px;
      border-radius: 5px;
      background: var(--cx-bg-accent);
      color: var(--cx-text-accent);
      font-size: 10.5px;
      font-weight: var(--cx-weight-semibold);
    }

    .end {
      flex: none;
      margin-left: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      white-space: nowrap;
    }

    .chevron {
      margin-left: var(--cx-space-1);
    }

    .badge + .chevron,
    .name + .chevron {
      margin-left: auto;
    }

    /* The menu lies over the window, outside this element; its entries are this template's. */
    .sensor-menu {
      max-width: min(420px, calc(100vw - 24px));
    }

    .entry {
      display: flex;
      flex: 1;
      flex-direction: column;
      min-width: 0;
      padding: 3px 0;
    }

    .entry span {
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .meta {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }
  `,
})
export class SensorPicker {
  protected readonly store = inject(SensorStore);
  private readonly capabilities = inject(Capabilities);

  protected readonly filters: readonly { id: SensorFilter; label: string }[] = [
    { id: 'all', label: 'All sensors' },
    { id: 'logged', label: 'Logged sensors' },
  ];

  protected readonly device = computed(() => this.store.selectedDevice());

  protected readonly icon = computed(() => hardwareIcon(this.device()?.kind ?? ''));

  /** The counts at the field's end: what the list's meta line says, without the kind the badge names. */
  protected readonly counts = computed(() => {
    const device = this.device();

    return device ? deviceMeta(device).split(' · ').slice(1).join(' · ') : '';
  });

  protected readonly empty = computed(() =>
    this.store.loading() ? 'Loading…' : (this.store.liveError() ?? 'No hardware found'),
  );

  protected readonly sources = computed(() => externalSources(this.capabilities));

  protected kind(kind: string): string {
    return hardwareKind(kind);
  }

  protected meta(device: Parameters<typeof deviceMeta>[0]): string {
    return deviceMeta(device);
  }
}
