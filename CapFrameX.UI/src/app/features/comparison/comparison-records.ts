import { Dialog } from '@angular/cdk/dialog';
import { CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { ComparisonData, ComparisonEntry } from './comparison-data';
import { ComparisonState } from './comparison-state';
import { askName } from './name-dialog';

/**
 * The chosen captures, one row each: the colour a capture has in every chart, its label, and
 * what it is.
 *
 * A row's menu - the button at its end, or a right click on the row - renames the capture for this
 * comparison or takes it out. Clearing all of them is the record list's: the cross in its heading.
 */
@Component({
  selector: 'cx-comparison-records',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon],
  host: { class: 'cx-comparison-records' },
  template: `
    <ul class="rows" aria-label="Captures in this comparison">
      @for (entry of data.entries(); track entry.id) {
        <li class="row" [cdkContextMenuTriggerFor]="menu" [cdkContextMenuTriggerData]="{ $implicit: entry }">
          <div class="who">
            <i class="swatch" [style.background]="entry.color" aria-hidden="true"></i>
            <b [attr.title]="entry.label">{{ entry.label }}</b>
            @if (entry.problem; as problem) {
              <span class="meta problem" [attr.title]="problem">{{ problem }}</span>
            } @else {
              <span class="meta" [attr.title]="entry.summary.name">{{ entry.meta }}</span>
            }
          </div>

          <button
            #more
            type="button"
            class="cx-icon-button more"
            [attr.aria-label]="'More for ' + entry.label"
            [cdkMenuTriggerFor]="menu"
            [cdkMenuTriggerData]="{ $implicit: entry, button: more }"
          >
            <cx-icon name="dots" [size]="15" />
          </button>
        </li>
      }
    </ul>

    <ng-template #menu let-entry let-button="button">
      <div class="cx-menu" cdkMenu>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="rename(entry, button)">
          Rename in this comparison…
        </button>
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="data.remove(entry.id)">
          Remove from the comparison
        </button>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: block;
      flex: none;
      padding: var(--cx-space-6) var(--cx-space-7);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .rows {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-6);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .row {
      display: grid;
      grid-template-columns: minmax(0, 1fr) 26px;
      gap: var(--cx-space-6);
      align-items: center;
    }

    .who {
      display: grid;
      grid-template-columns: 10px minmax(0, 1fr);
      gap: 0 8px;
      align-items: center;
      min-width: 0;
    }

    .swatch {
      width: 9px;
      height: 9px;
      border-radius: 3px;
    }

    .who b {
      overflow: hidden;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .meta {
      grid-column: 2;
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .meta.problem {
      color: var(--cx-alert-text);
    }

    .more {
      width: 26px;
      height: 26px;
      color: var(--cx-text-faint);
    }

    .more:hover,
    .more:focus-visible {
      color: var(--cx-text);
    }
  `,
})
export class ComparisonRecords {
  protected readonly data = inject(ComparisonData);

  private readonly state = inject(ComparisonState);
  private readonly dialog = inject(Dialog);

  /** Names one capture for this comparison; an empty name gives it its label back. */
  protected async rename(entry: ComparisonEntry, button?: HTMLElement): Promise<void> {
    const name = await askName(this.dialog, {
      title: 'Name this capture',
      subtitle: entry.summary.name,
      field: 'Name in this comparison',
      value: this.state.customLabels().get(entry.id) ?? entry.label,
      placeholder: 'Leave empty for the label of the others',
      confirm: 'Rename',
      allowEmpty: true,
      maxLength: 200,
      returnFocusTo: button,
    });

    // Taking the label it already had is not naming it: the capture keeps following the label
    // choice.
    if (name !== null && !(name === entry.label && !this.state.customLabels().has(entry.id))) {
      this.state.rename(entry.id, name);
    }
  }
}
