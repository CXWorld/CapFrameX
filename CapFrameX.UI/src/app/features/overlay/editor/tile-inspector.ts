import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Switch } from '../../../ui/switch/switch';
import { OverlayEditorStore } from './editor-store';
import { kindName, shown, tileName } from './tiles';

/** The numbers of a tile's place, by the names the service has for them. */
const PLACE = [
  { id: 'x', label: 'X', of: 'x' },
  { id: 'y', label: 'Y', of: 'y' },
  { id: 'frameWidth', label: 'Width', of: 'width' },
  { id: 'frameHeight', label: 'Height', of: 'height' },
] as const;

/**
 * What can be changed about the selected tile, and how the editor arranges.
 *
 * A field is sent when it is left or with Enter. What the design does not take goes back to what it was, and the
 * reason stands above the preview.
 */
@Component({
  selector: 'cx-tile-inspector',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Switch],
  host: { class: 'cx-tile-inspector' },
  template: `
    @if (store.selected(); as tile) {
      <section class="card" aria-labelledby="cx-tile-heading">
        <h4 id="cx-tile-heading">{{ kind(tile.kind) }}</h4>
        <label class="cx-field">
          <span>Label</span>
          <input type="text" maxlength="120" [value]="label()" [disabled]="!store.canEdit()" (change)="text('label', $any($event.target))" (keydown.enter)="$any($event.target).blur()" />
        </label>

        <div class="place">
          @for (number of place; track number.id) {
            <label class="cx-field">
              <span>{{ number.label }}</span>
              <input
                type="number"
                step="any"
                [value]="shown(tile.frame[number.of])"
                [disabled]="!store.canEdit() || (number.id === 'frameHeight' && tile.fixedHeight)"
                [attr.aria-label]="number.label + ' of ' + name(tile)"
                (change)="number_(number.id, tile.frame[number.of], $any($event.target))"
                (keydown.enter)="$any($event.target).blur()"
              />
            </label>
          }
        </div>
        @if (tile.fixedHeight) {
          <p class="about">Its height follows from what it shows.</p>
        } @else if (tile.kind === 'container') {
          <p class="about">What is in it grows and shrinks with it.</p>
        }

        <span class="option">
          <cx-switch label="Locked" [checked]="tile.locked" [disabled]="store.levelLocked()" (checkedChange)="lock($event)" />
          <span>
            Locked
            <span class="hint">{{ store.levelLocked() ? 'The container around it is locked.' : 'It cannot be moved or changed.' }}</span>
          </span>
        </span>
      </section>
    }

    @if (store.document(); as document) {
      <section class="card" aria-labelledby="cx-grid-heading">
        <h4 id="cx-grid-heading">Arranging</h4>
        @if (document.layout === 'grid') {
          <p class="about">This design arranges its tiles itself. Moving one gives every tile the place it has now.</p>
        }
        <span class="option">
          <cx-switch label="Snap to tiles" [(checked)]="store.snapToTiles" />
          <span>
            Snap to tiles
            <span class="hint">Edges, centres and equal distances. Hold Alt to place freely.</span>
          </span>
        </span>
        <span class="option">
          <cx-switch label="Snap to grid" [checked]="document.snapToGrid" (checkedChange)="design('snapToGrid', $event)" />
          Snap to grid
        </span>
        <span class="option">
          <cx-switch label="Show grid" [checked]="document.showGrid" (checkedChange)="design('showGrid', $event)" />
          Show grid
        </span>
        <label class="cx-field cell">
          <span>Cell of the grid</span>
          <input
            type="number"
            min="1"
            max="128"
            [value]="document.gridSize"
            (change)="cell(document.gridSize, $any($event.target))"
            (keydown.enter)="$any($event.target).blur()"
          />
        </label>
      </section>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-width: 0;
      overflow-y: auto;
      scrollbar-width: thin;
    }

    .card {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-4);
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    h4 {
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .place {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: var(--cx-space-3) var(--cx-space-4);
    }

    input {
      width: 100%;
      min-width: 0;
      box-sizing: border-box;
    }

    input:disabled {
      opacity: 0.55;
    }

    .cell {
      width: 50%;
    }

    .option {
      display: flex;
      align-items: flex-start;
      gap: var(--cx-space-4);
      font-size: var(--cx-text-12);
    }

    .hint,
    .about {
      display: block;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }
  `,
})
export class TileInspector {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly place = PLACE;
  protected readonly kind = kindName;
  protected readonly name = tileName;
  protected readonly shown = shown;

  protected readonly label = computed(() => {
    const label = this.store.selected()?.fields['label'];

    return typeof label === 'string' ? label : '';
  });

  protected async text(field: string, input: HTMLInputElement): Promise<void> {
    if (input.value !== this.label() && !(await this.change(field, input.value))) {
      input.value = this.label();
    }
  }

  protected async number_(field: string, before: number, input: HTMLInputElement): Promise<void> {
    const value = input.valueAsNumber;

    // A field shows two decimals: one that was only looked at does not round its tile.
    if (value === shown(before)) {
      return;
    }

    if (!Number.isFinite(value) || !(await this.change(field, value))) {
      input.value = String(shown(before));
    }
  }

  protected async cell(before: number, input: HTMLInputElement): Promise<void> {
    const value = input.valueAsNumber;

    if (value !== before && (!Number.isFinite(value) || !(await this.design('gridSize', value)))) {
      input.value = String(before);
    }
  }

  protected lock(locked: boolean): void {
    void this.change('locked', locked);
  }

  protected design(field: string, value: unknown): Promise<boolean> {
    return this.store.edit([{ op: 'setDocument', values: { [field]: value } }]);
  }

  private change(field: string, value: unknown): Promise<boolean> {
    return this.store.edit([{ op: 'updateTile', path: this.store.selected()!.path, values: { [field]: value } }]);
  }
}
