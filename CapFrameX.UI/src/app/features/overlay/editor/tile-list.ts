import { CdkDrag, CdkDragDrop, CdkDropList } from '@angular/cdk/drag-drop';
import { ChangeDetectionStrategy, Component, ElementRef, Injector, afterNextRender, effect, inject, output } from '@angular/core';

import { OverlayEditorTileDto } from '../../../data-access/overlay-editor-client';
import { Icon } from '../../../ui/icon/icon';
import { OverlayEditorStore } from './editor-store';
import { kindIcon, kindName, parentOf, tileName } from './tiles';

/**
 * The tiles of the level being edited, in the order they are drawn: a later one lies over an earlier one.
 *
 * Dragging a row changes that order, as the two buttons below do for the keyboard. A container is entered with its
 * arrow or a double click, and left with the way above the list. That takes a tile too, which is dragged there from the
 * picture and leaves its container. A click with Ctrl selects one more.
 */
@Component({
  selector: 'cx-tile-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkDrag, CdkDropList, Icon],
  host: { class: 'cx-tile-list' },
  template: `
    <nav class="way" aria-label="Level">
      @if (store.way().length > 0) {
        <button type="button" class="step" data-level="" [class.below]="store.levelBelow() === ''" (click)="store.enter('')">Design</button>
        @for (container of store.way(); track container.path; let last = $last) {
          <cx-icon name="chevron-right" [size]="12" />
          <button
            type="button"
            class="step"
            [attr.data-level]="last ? null : container.path"
            [class.below]="store.levelBelow() === container.path"
            [attr.aria-current]="last ? 'true' : null"
            [disabled]="last"
            (click)="store.enter(container.path)"
          >
            {{ name(container) }}
          </button>
        }
      } @else {
        <span class="about">Later ones lie over earlier ones.</span>
      }
    </nav>

    <ul cdkDropList [cdkDropListDisabled]="store.levelLocked()" (cdkDropListDropped)="reorder($event)">
      @for (tile of store.tiles(); track tile.path) {
        <li class="entry" cdkDrag cdkDragLockAxis="y" [cdkDragDisabled]="tile.locked" [class.on]="tile === store.selected()" [class.too]="store.several() && store.selection().includes(tile)">
          <button
            type="button"
            class="open"
            [attr.aria-current]="tile === store.selected() ? 'true' : null"
            [attr.aria-pressed]="store.several() ? store.selection().includes(tile) : null"
            (click)="choose(tile, $event)"
            (keydown)="key(tile, $event)"
            (dblclick)="open(tile)"
          >
            <cx-icon [name]="icon(tile.kind)" [size]="15" />
            <span class="text">
              <span class="name">{{ name(tile) }}</span>
              <span class="kind">{{ kind(tile.kind) }}</span>
            </span>
          </button>
          @if (tile.locked) {
            <cx-icon class="lock" name="lock" [size]="13" />
          }
          @if (tile.kind === 'container') {
            <button type="button" class="cx-icon-button inside" [attr.aria-label]="'Edit the tiles in ' + name(tile)" title="Edit the tiles in it" (click)="store.enter(tile.path)">
              <cx-icon name="chevron-right" [size]="14" />
            </button>
          }
        </li>
      } @empty {
        <li class="nothing">
          Nothing is in it yet.
          <button type="button" class="cx-button" (click)="wantsTiles.emit()">Add tiles</button>
        </li>
      }
    </ul>

    <footer>
      <button type="button" class="cx-icon-button" aria-label="Send backward" title="Send backward" [disabled]="!canMove(-1)" (click)="move(-1)"><cx-icon name="arrow-up" [size]="15" /></button>
      <button type="button" class="cx-icon-button" aria-label="Bring forward" title="Bring forward" [disabled]="!canMove(1)" (click)="move(1)"><cx-icon name="arrow-down" [size]="15" /></button>
      <span class="space"></span>
      @if (store.level() !== '') {
        <button type="button" class="cx-icon-button" aria-label="Take out of the container" title="Take out of the container" [disabled]="!store.canEditAll()" (click)="takeOut()">
          <cx-icon name="arrow-up-right" [size]="15" />
        </button>
      }
      <button type="button" class="cx-icon-button" aria-label="Put into a container" title="Put what is selected into a new container" [disabled]="!store.canEditAll()" (click)="contain()">
        <cx-icon name="box" [size]="15" />
      </button>
      <button type="button" class="cx-icon-button" aria-label="Duplicate" title="Duplicate" [disabled]="!store.canEdit()" (click)="duplicate()"><cx-icon name="copy" [size]="15" /></button>
      <button type="button" class="cx-icon-button" aria-label="Remove" title="Remove (Delete)" [disabled]="!store.canEditAll()" (click)="remove()"><cx-icon name="trash" [size]="15" /></button>
    </footer>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-3);
      min-height: 0;
    }

    .nothing {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-4);
      padding: var(--cx-space-6);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .way {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 2px;
      min-height: 22px;
      padding: 0 var(--cx-space-2);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .step {
      max-width: 150px;
      padding: 2px 4px;
      border: 0;
      border-radius: 4px;
      background: transparent;
      color: var(--cx-text-accent);
      font: inherit;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      cursor: pointer;
    }

    /* A tile in the hand goes to this level. */
    .step.below {
      background: #8ee53f;
      color: #10141c;
    }

    .step:disabled {
      color: var(--cx-text-muted);
      cursor: default;
    }

    ul {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: 2px;
      min-height: 0;
      margin: 0;
      padding: 0;
      overflow-y: auto;
      list-style: none;
    }

    .entry {
      display: flex;
      flex: none;
      align-items: center;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      background: transparent;
    }

    .entry:hover {
      background: var(--cx-hover);
    }

    .entry.on {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .entry.too:not(.on) {
      border: 1px dashed var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .entry.cdk-drag-preview {
      background: var(--cx-bg-raised);
      box-shadow: 0 6px 18px rgb(0 0 0 / 0.3);
      color: var(--cx-text);
      list-style: none;
    }

    .entry.cdk-drag-placeholder {
      opacity: 0.35;
    }

    .open {
      display: flex;
      flex: 1;
      align-items: center;
      gap: var(--cx-space-4);
      min-width: 0;
      padding: 5px 8px;
      border: 0;
      border-radius: inherit;
      background: transparent;
      color: var(--cx-text);
      font: inherit;
      text-align: left;
      cursor: pointer;
    }

    .open cx-icon {
      flex: none;
      color: var(--cx-text-muted);
    }

    .text {
      display: flex;
      flex: 1;
      flex-direction: column;
      min-width: 0;
      line-height: 1.3;
    }

    .name {
      font-size: 12.5px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .kind {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .lock {
      flex: none;
      margin-right: 6px;
      color: var(--cx-text-muted);
    }

    .inside {
      flex: none;
      width: 26px;
      height: 26px;
      margin-right: 3px;
    }

    footer {
      display: flex;
      flex: none;
      align-items: center;
      gap: 2px;
      margin: 0 calc(-1 * var(--cx-space-4));
      padding: var(--cx-space-2) var(--cx-space-4);
      border-top: 1px solid var(--cx-line);
    }

    .space {
      flex: 1;
    }

    .cx-icon-button:disabled {
      opacity: 0.4;
      cursor: default;
    }
  `,
})
export class TileList {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly name = tileName;
  protected readonly kind = kindName;
  protected readonly icon = kindIcon;

  /** Somebody wants to fill a container. */
  readonly wantsTiles = output<void>();

  constructor() {
    const list = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const injector = inject(Injector);

    // A tile that was clicked in the picture is in sight here.
    effect(() => {
      if (this.store.selected()) {
        afterNextRender(() => list.querySelector<HTMLElement>('.entry.on')?.scrollIntoView?.({ block: 'nearest' }), { injector });
      }
    });
  }

  protected choose(tile: OverlayEditorTileDto, event: MouseEvent): void {
    if (event.ctrlKey) {
      this.store.toggle(tile.path);
    } else {
      this.store.select(tile.path);
    }
  }

  /** Enter and Space press a button; with Ctrl they do here what a click does with it. */
  protected key(tile: OverlayEditorTileDto, event: KeyboardEvent): void {
    if (event.ctrlKey && (event.key === 'Enter' || event.key === ' ')) {
      event.preventDefault();
      this.store.toggle(tile.path);
    }
  }

  protected open(tile: OverlayEditorTileDto): void {
    if (tile.kind === 'container') {
      this.store.enter(tile.path);
    }
  }

  protected reorder(event: CdkDragDrop<unknown>): void {
    const tile = this.store.tiles()[event.previousIndex];

    if (tile && event.previousIndex !== event.currentIndex) {
      void this.store.edit([{ op: 'moveTile', path: tile.path, index: event.currentIndex }]);
    }
  }

  protected canMove(by: number): boolean {
    const index = this.index() + by;

    return this.store.canEdit() && index >= 0 && index < this.store.tiles().length;
  }

  protected move(by: number): void {
    void this.store.edit([{ op: 'moveTile', path: this.store.selected()!.path, index: this.index() + by }]);
  }

  protected duplicate(): void {
    void this.store.edit([{ op: 'duplicateTile', path: this.store.selected()!.path }]);
  }

  protected remove(): void {
    void this.store.edit([{ op: 'removeTile', paths: this.store.paths() }]);
  }

  protected contain(): void {
    void this.store.edit([{ op: 'placeIntoContainer', paths: this.store.paths() }]);
  }

  protected takeOut(): void {
    void this.store.edit([{ op: 'moveTile', paths: this.store.paths(), parent: parentOf(this.store.level()) }]);
  }

  private index(): number {
    return this.store.tiles().findIndex((tile) => tile === this.store.selected());
  }
}
