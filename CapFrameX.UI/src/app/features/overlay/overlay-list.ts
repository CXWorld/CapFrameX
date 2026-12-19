import { CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { SearchField } from '../../ui/search-field/search-field';
import { OverlayStore } from './overlay-store';
import { OverlayThumb } from './overlay-thumb';

/**
 * The designs: the user's first, then the ones CapFrameX ships.
 *
 * A click looks at a design; nothing happens in the game. The menu of a row - its button, or a
 * right click - has what can be done with the design without looking at it first. The one the
 * service shows in the game says so.
 *
 * Beside the workspace as every context list, or inside it (`inline`) in a compact window.
 */
@Component({
  selector: 'cx-overlay-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon, NgTemplateOutlet, OverlayThumb, SearchField],
  host: { class: 'cx-overlay-list', '[class.inline]': 'inline()' },
  template: `
    <header>
      <h2>Overlays</h2>
      @if (store.canEdit() && !inline()) {
        <button #begin type="button" class="cx-icon-button" aria-label="New overlay" title="New overlay" (click)="store.begin(begin)">
          <cx-icon name="plus" [size]="16" />
        </button>
      }
      <button #take type="button" class="cx-icon-button" aria-label="Import a design file" title="Import a design file" (click)="file.click()">
        <cx-icon name="file-import" [size]="16" />
      </button>
      <input #file class="file" type="file" accept=".json,application/json" tabindex="-1" aria-hidden="true" (change)="import(file, take)" />
    </header>

    <cx-search-field [(value)]="store.filter" placeholder="Search overlays" />

    <div class="sections">
      @if (!store.loaded()) {
        <p class="note">Asking the service…</p>
      } @else {
        <h3 class="section" id="cx-overlay-own">My overlays</h3>
        @if (store.matchingOwn().length > 0) {
          <ng-container [ngTemplateOutlet]="entries" [ngTemplateOutletContext]="{ $implicit: store.matchingOwn(), label: 'cx-overlay-own' }" />
        } @else {
          <p class="note">{{ store.own().length > 0 ? 'None matches.' : 'None yet. Copy a shipped design, begin a new one, or import a design file of CapFrameX 1.x.' }}</p>
        }

        <h3 class="section" id="cx-overlay-shipped">
          Shipped designs
          <span>{{ store.matchingShipped().length }}</span>
        </h3>
        @if (store.matchingShipped().length > 0) {
          <ng-container [ngTemplateOutlet]="entries" [ngTemplateOutletContext]="{ $implicit: store.matchingShipped(), label: 'cx-overlay-shipped' }" />
        } @else {
          <p class="note">{{ store.shipped().length > 0 ? 'None matches.' : 'This service ships none.' }}</p>
        }
      }
    </div>

    <ng-template #entries let-entries let-label="label">
      <ul [attr.aria-labelledby]="label">
        @for (entry of entries; track entry.id) {
          <li
            class="entry"
            [class.on]="entry.id === store.selected()?.id"
            [cdkContextMenuTriggerFor]="menu"
            [cdkContextMenuTriggerData]="{ $implicit: entry.id }"
          >
            <button
              type="button"
              class="open"
              [attr.aria-current]="entry.id === store.selected()?.id ? 'true' : null"
              [attr.title]="entry.name"
              (click)="store.choose(entry.id)"
            >
              <cx-overlay-thumb [entry]="entry" />
              <span class="text">
                <span class="name">{{ entry.name }}</span>
                @if (entry.id === store.activeId()) {
                  <span class="active">{{ store.state()?.visible ? 'Active' : 'Active, hidden' }}</span>
                }
              </span>
            </button>
            <button
              #more
              type="button"
              class="cx-icon-button more"
              [attr.aria-label]="'More for ' + entry.name"
              [cdkMenuTriggerFor]="menu"
              [cdkMenuTriggerData]="{ $implicit: entry.id, button: more }"
            >
              <cx-icon name="dots" [size]="14" />
            </button>
          </li>
        }
      </ul>
    </ng-template>

    <!-- By id: the CDK keeps a menu's context from its first opening, and a design may be renamed since. -->
    <ng-template #menu let-id let-button="button">
      <div class="cx-menu" cdkMenu>
        @if (store.find(id); as entry) {
          @if (id !== store.activeId()) {
            <button type="button" class="cx-menu-item" cdkMenuItem [cdkMenuItemDisabled]="!store.state()?.available" (cdkMenuItemTriggered)="show(id)">
              Show in game
            </button>
          }
          @if (entry.shipped) {
            <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.copy(entry, button)">Copy to my overlays…</button>
          } @else {
            <button type="button" class="cx-menu-item" cdkMenuItem [cdkMenuItemDisabled]="!store.canEdit() || inline()" (cdkMenuItemTriggered)="store.edit(id)">Edit</button>
            <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.rename(entry, button)">Rename…</button>
            <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.copy(entry, button)">Duplicate…</button>
            <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.export(entry)">Export</button>
            <hr class="cx-menu-separator" />
            <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.remove(entry, button)">Delete…</button>
          }
        }
      </div>
    </ng-template>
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

    :host(.inline) {
      flex: 1;
      width: auto;
      min-height: 240px;
      padding: 0;
      border: 0;
      background: none;
    }

    header {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-1);
      height: var(--cx-list-header);
      padding-left: var(--cx-space-2);
    }

    h2 {
      flex: 1;
      font-size: var(--cx-text-13);
      font-weight: var(--cx-heading-weight);
    }

    .file {
      display: none;
    }

    .sections {
      display: flex;
      flex: 1;
      flex-direction: column;
      min-height: 0;
      padding-bottom: var(--cx-space-4);
      overflow-y: auto;
    }

    .section {
      display: flex;
      align-items: center;
      justify-content: space-between;
      margin: var(--cx-space-4) 0 var(--cx-space-2);
      padding: 0 var(--cx-space-2);
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .section:first-child {
      margin-top: var(--cx-space-2);
    }

    .section span {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      letter-spacing: 0;
    }

    ul {
      display: flex;
      flex-direction: column;
      gap: 2px;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .entry {
      display: flex;
      position: relative;
      align-items: center;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
    }

    .entry:hover {
      background: var(--cx-hover);
    }

    .entry.on {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .open {
      display: flex;
      flex: 1;
      align-items: center;
      gap: var(--cx-space-4);
      min-width: 0;
      padding: 5px;
      border: 0;
      border-radius: inherit;
      background: transparent;
      color: var(--cx-text);
      font: inherit;
      text-align: left;
      cursor: pointer;
    }

    .text {
      display: flex;
      flex: 1;
      flex-direction: column;
      align-items: flex-start;
      gap: 3px;
      min-width: 0;
    }

    /* Two lines: the names of the shipped designs end in what tells them apart. */
    .name {
      display: -webkit-box;
      -webkit-box-orient: vertical;
      -webkit-line-clamp: 2;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      line-height: 1.3;
      overflow: hidden;
      overflow-wrap: anywhere;
    }

    .active {
      padding: 0 6px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-good-bg);
      color: var(--cx-good);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      line-height: 16px;
    }

    /* The menu button shows where the pointer or the keyboard is. */
    .more {
      position: absolute;
      right: 4px;
      width: 26px;
      height: 26px;
      opacity: 0;
    }

    .entry:hover .more,
    .more:focus-visible,
    .more[aria-expanded='true'] {
      background: var(--cx-bg-raised);
      opacity: 1;
    }

    .note {
      padding: var(--cx-space-2);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.5;
    }
  `,
})
export class OverlayList {
  protected readonly store = inject(OverlayStore);

  /** Whether it lies inside the workspace of a compact window. */
  readonly inline = input(false);

  constructor() {
    const list = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const injector = inject(Injector);
    const selected = computed(() => this.store.selected()?.id);

    // The design that is looked at is in sight: the active one when the view opens, a copy just made.
    effect(() => {
      if (selected()) {
        afterNextRender(() => list.querySelector<HTMLElement>('.entry.on')?.scrollIntoView?.({ block: 'nearest' }), { injector });
      }
    });
  }

  protected show(id: string): void {
    this.store.choose(id);
    void this.store.show(id);
  }

  protected import(input: HTMLInputElement, button: HTMLElement): void {
    const file = input.files?.[0];

    // So the same file can be chosen again.
    input.value = '';

    if (file) {
      void this.store.import(file, button);
    }
  }
}
