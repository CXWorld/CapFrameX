import { CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { ComparisonSetSummaryDto } from '../../data-access/comparison-contracts';
import { Icon } from '../../ui/icon/icon';
import { ComparisonNavigator } from './comparison-navigator';
import { SavedSets } from './saved-sets';

/**
 * "Saved sets" in the context list, above the captures, as the comparison mockup draws it: one row
 * per set with how many captures it holds, the open one marked. A click opens a set; its menu - the
 * button at the end of the row, or a right click - renames, duplicates, closes or deletes it.
 *
 * A list of a few rows that scrolls on its own beyond them, so the captures keep their room.
 */
@Component({
  selector: 'cx-saved-sets-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon],
  host: { class: 'cx-saved-sets-list' },
  template: `
    <h3 id="cx-saved-sets" class="section">Saved sets</h3>

    @if (sets.sets().length > 0) {
      <ul class="sets" aria-labelledby="cx-saved-sets">
        @for (set of sets.sets(); track set.id) {
          <li
            class="set"
            [class.on]="set.id === sets.open()?.id"
            [cdkContextMenuTriggerFor]="menu"
            [cdkContextMenuTriggerData]="{ $implicit: set.id }"
          >
            <button
              type="button"
              class="open"
              [attr.aria-current]="set.id === sets.open()?.id ? 'true' : null"
              [attr.title]="set.description || set.name"
              (click)="navigator.openSet(set.id)"
            >
              <cx-icon name="bookmark" [size]="15" />
              <span class="name">{{ set.name }}</span>
              @if (set.missingCount > 0) {
                <span class="missing" [attr.title]="set.missingCount + ' of its captures are no longer in the library'">
                  {{ set.missingCount }} gone
                </span>
              }
              <span class="count">{{ set.recordCount }}</span>
            </button>
            <button
              #more
              type="button"
              class="cx-icon-button more"
              [attr.aria-label]="'More for the set ' + set.name"
              [cdkMenuTriggerFor]="menu"
              [cdkMenuTriggerData]="{ $implicit: set.id, button: more }"
            >
              <cx-icon name="dots" [size]="14" />
            </button>
          </li>
        }
      </ul>
    } @else if (sets.loaded()) {
      <p class="note">Nothing saved yet. "Save set" keeps a comparison under a name.</p>
    }

    <!-- By id: the CDK keeps a menu's context from its first opening, and a set may be renamed since. -->
    <ng-template #menu let-id let-button="button">
      <div class="cx-menu" cdkMenu>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="navigator.openSet(id)">Open</button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="rename(id, button)">Rename…</button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="duplicate(id, button)">Duplicate…</button>
        @if (id === sets.open()?.id) {
          <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="navigator.closeSet()">Close</button>
        }
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="remove(id, button)">Delete…</button>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: 2px;
      min-height: 0;
    }

    .section {
      padding: 4px var(--cx-space-2) var(--cx-space-2);
      color: var(--cx-text-faint);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      line-height: 15px;
      text-transform: var(--cx-heading-transform);
    }

    :host-context([data-cx-skin='gnome']) .section,
    :host-context([data-cx-skin='kde']) .section {
      font-size: 11.5px;
    }

    .sets {
      display: flex;
      flex-direction: column;
      gap: 2px;
      max-height: 122px;
      margin: 0;
      padding: 0;
      overflow-y: auto;
      list-style: none;
      scrollbar-width: thin;
    }

    .set {
      display: flex;
      position: relative;
      align-items: center;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
    }

    .set:hover {
      background: var(--cx-hover);
    }

    .set.on {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .open {
      display: grid;
      flex: 1;
      grid-template-columns: 18px minmax(0, 1fr) auto auto;
      gap: 0 var(--cx-space-3);
      align-items: center;
      min-width: 0;
      height: 36px;
      padding: 0 var(--cx-space-4);
      border: 0;
      border-radius: inherit;
      background: transparent;
      color: var(--cx-text);
      font: inherit;
      text-align: left;
      cursor: pointer;
    }

    .open cx-icon {
      color: var(--cx-text-faint);
    }

    .set.on .open cx-icon {
      color: var(--cx-text-accent);
    }

    .name {
      overflow: hidden;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .count {
      min-width: 18px;
      padding: 1px 6px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      text-align: center;
    }

    .missing {
      color: var(--cx-warn);
      font-size: var(--cx-text-11);
      white-space: nowrap;
    }

    /* The menu button shows where the pointer or the keyboard is, over the count. */
    .more {
      position: absolute;
      right: 4px;
      width: 26px;
      height: 26px;
      opacity: 0;
    }

    .set:hover .more,
    .more:focus-visible,
    .more[aria-expanded='true'] {
      background: var(--cx-bg-raised);
      opacity: 1;
    }

    .note {
      padding: 0 var(--cx-space-2) var(--cx-space-2);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.45;
    }
  `,
})
export class SavedSetsList {
  protected readonly sets = inject(SavedSets);
  protected readonly navigator = inject(ComparisonNavigator);

  protected rename(id: string, button?: HTMLElement): void {
    const set = this.find(id);

    if (set) {
      void this.sets.rename(set, button);
    }
  }

  protected duplicate(id: string, button?: HTMLElement): void {
    const set = this.find(id);

    if (set) {
      void this.sets.duplicate(set, button);
    }
  }

  protected async remove(id: string, button?: HTMLElement): Promise<void> {
    const set = this.find(id);

    if (set && (await this.sets.remove(set, button))) {
      this.navigator.followOpenSet();
    }
  }

  private find(id: string): ComparisonSetSummaryDto | undefined {
    return this.sets.sets().find((set) => set.id === id);
  }
}
