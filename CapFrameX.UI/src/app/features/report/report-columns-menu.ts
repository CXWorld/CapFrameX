import { CdkMenu, CdkMenuItem, CdkMenuItemCheckbox, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { ReportColumnDto } from '../../data-access/report-contracts';
import { Icon } from '../../ui/icon/icon';
import { MenuKeepOpen } from '../../ui/menu-keep-open/menu-keep-open';
import { COLUMN_GROUPS, GAME } from './report-format';
import { ReportStore } from './report-store';

/** A group of the picker with its columns and how many of them are shown. */
interface PickerGroup {
  readonly id: string;
  readonly label: string;
  readonly columns: readonly ReportColumnDto[];
  readonly shown: number;
}

/**
 * The column picker: a menu of the column groups, each with a submenu of its columns to tick.
 *
 * Forty columns are too many for one menu at the smallest window, so they are grouped as the
 * mockup draws it - capture, frame rate, frame timing, power, sensors - each group saying how many
 * of its columns are shown. Ticking keeps the submenu open (`cxMenuKeepOpen`); Space does too,
 * Enter closes it as a menu's Enter does. A click on a group the pointer has already opened leaves
 * it open as well. Where a shown column goes, and how to move it, is the table heading's menu; a
 * column shown again returns beside its neighbour in the catalogue.
 */
@Component({
  selector: 'cx-report-columns-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuItem, CdkMenuItemCheckbox, CdkMenuTrigger, Icon, MenuKeepOpen],
  template: `
    <button type="button" class="cx-button" [cdkMenuTriggerFor]="groupsMenu" [disabled]="groups().length === 0">
      <cx-icon name="columns-3" [size]="15" />
      Columns
      <cx-icon name="chevron-down" [size]="14" />
    </button>

    <ng-template #groupsMenu>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Show columns</div>
        @for (group of groups(); track group.id) {
          <button
            type="button"
            class="cx-menu-item group"
            cdkMenuItem
            cxMenuKeepOpen
            [cdkMenuTriggerFor]="columnsMenu"
            [cdkMenuTriggerData]="{ $implicit: group }"
          >
            {{ group.label }}
            <span class="count">{{ group.shown }} of {{ group.columns.length }}</span>
            <cx-icon name="chevron-right" [size]="13" />
          </button>
        }
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.resetColumns()">
          Reset to the default columns
        </button>
      </div>
    </ng-template>

    <ng-template #columnsMenu let-group>
      <div class="cx-menu" cdkMenu [attr.aria-label]="group.label + ' columns'">
        <div class="cx-menu-label">{{ group.label }}</div>
        @for (column of group.columns; track column.key) {
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemCheckbox
            cxMenuKeepOpen
            [title]="column.description"
            [cdkMenuItemChecked]="isShown(column.key)"
            (cdkMenuItemTriggered)="store.setColumn(column.key, !isShown(column.key))"
          >
            {{ column.name }}
          </button>
        }
      </div>
    </ng-template>
  `,
  styles: `
    .group .count {
      margin-left: auto;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    .group cx-icon {
      color: var(--cx-text-faint);
    }
  `,
})
export class ReportColumnsMenu {
  protected readonly store = inject(ReportStore);

  private readonly shown = computed(() => new Set(this.store.columnKeys()));

  protected readonly groups = computed<readonly PickerGroup[]>(() => {
    const columns = this.store.allColumns().filter((column) => column.key !== GAME);
    const shown = this.shown();

    return COLUMN_GROUPS.map((group) => {
      const members = columns.filter((column) => column.group === group.id);

      return { ...group, columns: members, shown: members.filter((column) => shown.has(column.key)).length };
    }).filter((group) => group.columns.length > 0);
  });

  protected isShown(key: string): boolean {
    return this.shown().has(key);
  }
}
