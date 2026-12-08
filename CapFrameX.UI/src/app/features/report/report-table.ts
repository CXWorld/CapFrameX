import { CdkContextMenuTrigger, CdkMenu, CdkMenuItem } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { ReportColumnDto } from '../../data-access/report-contracts';
import { Icon } from '../../ui/icon/icon';
import { GAME } from './report-format';
import { ReportStore } from './report-store';

/**
 * The report as a table that scrolls inside its frame.
 *
 * The heading row stays at the top, the game at the left and the row of averages at the bottom
 * while the rest scrolls (sticky cells; the table's own scrolling, so a screen reader reads one
 * table). The frame is one stop in the tab order, so the arrow keys scroll it without a mouse.
 *
 * A heading is a button that orders the rows by its column, up and then down, as 1.x's table
 * does. Its context menu - right click, Shift+F10 or the menu key - orders it either way, puts the
 * rows back in the order they were chosen, and moves or hides the column. The cells are written by
 * the store once per report, so a new order moves rows rather than writing eight thousand cells.
 */
@Component({
  selector: 'cx-report-table',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkContextMenuTrigger, CdkMenu, CdkMenuItem, Icon],
  host: { class: 'cx-report-table' },
  template: `
    @let numeric = store.numeric();
    <div class="scroll" tabindex="0" role="region" [attr.aria-label]="label()">
      <table class="cx-table">
        <thead>
          <tr>
            @for (column of store.columns(); track column.key; let index = $index) {
              <th
                scope="col"
                [class.num]="numeric[index]"
                [class.sorted]="store.sort()?.key === column.key"
                [attr.aria-sort]="ariaSort(column)"
                [title]="column.description"
              >
                <button
                  type="button"
                  class="heading"
                  [cdkContextMenuTriggerFor]="headingMenu"
                  [cdkContextMenuTriggerData]="{ $implicit: column, index: index }"
                  (click)="store.sortBy(column.key)"
                >
                  <span class="name">{{ column.name }}</span>
                  @if (column.unit) {
                    <span class="unit">{{ column.unit }}</span>
                  }
                  @if (store.sort()?.key === column.key) {
                    <cx-icon [name]="store.sort()!.direction === 'ascending' ? 'arrow-up' : 'arrow-down'" [size]="12" />
                  }
                </button>
              </th>
            }
          </tr>
        </thead>
        <tbody>
          @for (line of store.lines(); track line.id) {
            <tr [class.failed]="line.error">
              @for (cell of line.cells; track $index) {
                @if ($first) {
                  <th scope="row" [title]="line.error ?? cell">
                    @if (line.error) {
                      <cx-icon name="alert-triangle" [size]="13" />
                    }
                    {{ cell }}
                    @if (line.error) {
                      <span class="cx-visually-hidden">: {{ line.error }}</span>
                    }
                  </th>
                } @else if (cell === '') {
                  <td [class.num]="numeric[$index]"><span class="none" aria-hidden="true">–</span><span class="cx-visually-hidden">no value</span></td>
                } @else {
                  <td [class.num]="numeric[$index]">{{ cell }}</td>
                }
              }
            </tr>
          }
        </tbody>
        @if (store.averageCells(); as average) {
          <tfoot>
            <tr>
              @for (cell of average; track $index) {
                @if ($first) {
                  <th scope="row">{{ cell }}</th>
                } @else {
                  <td [class.num]="numeric[$index]">{{ cell }}</td>
                }
              }
            </tr>
          </tfoot>
        }
      </table>
    </div>

    <ng-template #headingMenu let-column let-index="index">
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">{{ column.name }}</div>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.sortTo(column.key, 'ascending')">
          Sort up
        </button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.sortTo(column.key, 'descending')">
          Sort down
        </button>
        <button
          type="button"
          class="cx-menu-item"
          cdkMenuItem
          [cdkMenuItemDisabled]="!store.sort()"
          (cdkMenuItemTriggered)="store.sortTo(column.key, null)"
        >
          Order as chosen
        </button>
        @if (column.key !== game) {
          <hr class="cx-menu-separator" />
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItem
            [cdkMenuItemDisabled]="index <= 1"
            (cdkMenuItemTriggered)="store.moveColumn(column.key, -1)"
          >
            Move left
          </button>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItem
            [cdkMenuItemDisabled]="index >= store.columns().length - 1"
            (cdkMenuItemTriggered)="store.moveColumn(column.key, 1)"
          >
            Move right
          </button>
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.setColumn(column.key, false)">
            Hide column
          </button>
        }
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-height: 0;
      overflow: hidden;
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    /* Positioned, so what is positioned inside - the visually hidden texts - stays inside its frame. */
    .scroll {
      position: relative;
      flex: 1;
      min-width: 0;
      min-height: 0;
      overflow: auto;
      border-radius: inherit;
    }

    .scroll:focus-visible {
      outline-offset: -2px;
    }

    /* Separate borders: a sticky cell keeps its own line, a collapsed one leaves it behind. */
    table {
      width: max-content;
      min-width: 100%;
      border-collapse: separate;
      border-spacing: 0;
    }

    th,
    td {
      white-space: nowrap;
      background-color: var(--cx-card-bg);
    }

    thead th {
      position: sticky;
      top: 0;
      z-index: 2;
      height: 32px;
      padding: 0;
    }

    /* The game: at the left while the columns scroll under it. */
    th:first-child {
      position: sticky;
      left: 0;
      z-index: 1;
      max-width: 220px;
      overflow: hidden;
      text-overflow: ellipsis;
      box-shadow: inset -1px 0 var(--cx-line-strong);
      font-weight: var(--cx-weight-medium);
      text-align: left;
    }

    thead th:first-child {
      z-index: 3;
    }

    /* The game names its row: a heading for a screen reader, a cell to the eye. */
    tbody th,
    tfoot th {
      height: 30px;
      border-bottom: 1px solid var(--cx-line);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
    }

    .heading {
      display: inline-flex;
      align-items: center;
      justify-content: inherit;
      gap: 4px;
      width: 100%;
      height: 100%;
      padding: 0 var(--cx-space-4);
      border: 0;
      background: none;
      color: var(--cx-text-muted);
      font: inherit;
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      cursor: pointer;
    }

    th.num .heading {
      justify-content: flex-end;
    }

    th:not(.num) .heading {
      justify-content: flex-start;
    }

    .heading:hover,
    .sorted .heading {
      color: var(--cx-text);
    }

    .sorted .heading cx-icon {
      color: var(--cx-text-accent);
    }

    .heading:focus-visible {
      outline-offset: -2px;
    }

    .unit {
      color: var(--cx-text-faint);
      font-weight: var(--cx-weight-normal);
    }

    /* A translucent hover over an opaque cell: a sticky cell must hide what scrolls beneath it. */
    tbody tr:hover > * {
      background-image: linear-gradient(var(--cx-hover), var(--cx-hover));
    }

    .cx-table tbody tr:hover td {
      background-color: var(--cx-card-bg);
    }

    .none {
      color: var(--cx-text-faint);
    }

    .failed th {
      color: var(--cx-text-muted);
    }

    .failed cx-icon {
      margin-right: 4px;
      color: var(--cx-alert);
      vertical-align: -2px;
    }

    /* The row of averages: at the bottom while the rows scroll. */
    tfoot th,
    tfoot td {
      position: sticky;
      bottom: 0;
      z-index: 1;
      height: 30px;
      border-top: 1px solid var(--cx-line-strong);
      background-color: color-mix(in srgb, var(--cx-text-accent) 9%, var(--cx-card-bg));
      font-weight: var(--cx-weight-semibold);
    }

    tfoot th {
      z-index: 2;
      color: var(--cx-text-accent);
    }
  `,
})
export class ReportTable {
  protected readonly store = inject(ReportStore);
  protected readonly game = GAME;

  protected readonly label = computed(() => {
    const rows = this.store.lines().length;

    return `Report of ${rows} ${rows === 1 ? 'capture' : 'captures'}`;
  });

  protected ariaSort(column: ReportColumnDto): string | null {
    const sort = this.store.sort();

    return sort?.key === column.key ? sort.direction : null;
  }
}
