import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { MenuKeepOpen } from '../../ui/menu-keep-open/menu-keep-open';
import { Switch } from '../../ui/switch/switch';
import { ComparisonData } from './comparison-data';
import { ComparisonSortKey, SORT_KEYS, sortName } from './comparison-sort';
import { ComparisonState } from './comparison-state';
import { TOOL_STYLES } from './tool-styles';

/**
 * The order of the bars and the table, the capture the others are measured against, and whether
 * the captures of one game stay together: the three tools the mockup puts beside the tabs.
 *
 * The sort menu holds two choices that are made together - by what, and which way - so a click on
 * an entry leaves it open (`cxMenuKeepOpen`), with the rows behind it already in the new order; a
 * click beside it or Escape closes it. The baseline's menu is one choice and closes with it, as
 * every menu of one choice does.
 */
@Component({
  selector: 'cx-order-tools',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger, Icon, MenuKeepOpen, Switch],
  host: { class: 'cx-order-tools' },
  template: `
    <button type="button" class="tool" [cdkMenuTriggerFor]="sortMenu" [attr.aria-label]="'Sort: ' + sortText() + ', change the order'">
      <cx-icon [name]="state.sort().descending || state.sort().key === 'chosen' ? 'sort-descending' : 'sort-ascending'" [size]="14" />
      <span class="text">Sort: {{ sortText() }}</span>
      <cx-icon name="chevron-down" [size]="13" />
    </button>

    <button
      type="button"
      class="tool"
      [cdkMenuTriggerFor]="baselineMenu"
      [attr.aria-label]="'Baseline: ' + (data.baseline()?.label ?? 'none') + ', choose the capture the others are measured against'"
    >
      <span class="text">Baseline: {{ data.baseline()?.label }}</span>
      <cx-icon name="chevron-down" [size]="13" />
    </button>

    <span class="group">
      <cx-switch label="Keep the captures of a game together" [checked]="state.sort().grouped" (checkedChange)="group($event)" />
      <span aria-hidden="true">Group</span>
    </span>

    <ng-template #sortMenu>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Sort by</div>
        <div cdkMenuGroup>
          @for (option of options(); track option.key) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              cxMenuKeepOpen
              [cdkMenuItemChecked]="state.sort().key === option.key"
              (cdkMenuItemTriggered)="sortBy(option.key)"
            >
              {{ option.label }}
            </button>
          }
        </div>
        @if (state.sort().key !== 'chosen') {
          <hr class="cx-menu-separator" />
          <div cdkMenuGroup>
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              cxMenuKeepOpen
              [cdkMenuItemChecked]="state.sort().descending"
              (cdkMenuItemTriggered)="direction(true)"
            >
              {{ byLabel() ? 'Z to A' : 'Highest first' }}
            </button>
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              cxMenuKeepOpen
              [cdkMenuItemChecked]="!state.sort().descending"
              (cdkMenuItemTriggered)="direction(false)"
            >
              {{ byLabel() ? 'A to Z' : 'Lowest first' }}
            </button>
          </div>
        }
      </div>
    </ng-template>

    <ng-template #baselineMenu>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Measure against</div>
        <div cdkMenuGroup>
          @for (entry of data.entries(); track entry.id) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="data.baseline()?.id === entry.id"
              (cdkMenuItemTriggered)="state.baseline.set(entry.id)"
            >
              <i class="swatch" [style.background]="entry.color" aria-hidden="true"></i>
              {{ entry.label }}
            </button>
          }
        </div>
      </div>
    </ng-template>
  `,
  styles: [
    TOOL_STYLES,
    `
      :host {
        display: flex;
        align-items: center;
        gap: var(--cx-space-4);
        min-width: 0;
      }

      .tool {
        max-width: 190px;
      }

      .group {
        display: inline-flex;
        flex: none;
        align-items: center;
        gap: 7px;
        color: var(--cx-text-muted);
        font-size: 11.5px;
      }

      .swatch {
        flex: none;
        width: 9px;
        height: 9px;
        margin-right: 8px;
        border-radius: 3px;
      }
    `,
  ],
})
export class OrderTools {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);

  /** The orders on offer: a metric the comparison does not show is not one of them. */
  protected readonly options = computed(() => {
    const metrics = this.data.metrics();

    return SORT_KEYS.filter((key) => {
      const metric = /^metric-(\d)$/.exec(key);

      return !metric || Number(metric[1]) <= metrics.length;
    }).map((key) => {
      const metric = /^metric-(\d)$/.exec(key);
      const name = sortName(key);

      return {
        key,
        label: metric ? `${name[0].toUpperCase()}${name.slice(1)} (${metrics[Number(metric[1]) - 1].name})` : name[0].toUpperCase() + name.slice(1),
      };
    });
  });

  protected readonly sortText = computed(() => sortName(this.state.sort().key));

  protected readonly byLabel = computed(() => ['comment', 'cpu', 'gpu'].includes(this.state.sort().key));

  protected sortBy(key: ComparisonSortKey): void {
    this.state.sort.update((sort) => ({ ...sort, key }));
  }

  protected direction(descending: boolean): void {
    this.state.sort.update((sort) => ({ ...sort, descending }));
  }

  protected group(grouped: boolean): void {
    this.state.sort.update((sort) => ({ ...sort, grouped }));
  }
}
