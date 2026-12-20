import { ChangeDetectionStrategy, Component, output, signal } from '@angular/core';

import { Segmented, SegmentedOption } from '../../../ui/segmented/segmented';
import { TileList } from './tile-list';
import { Carried, TilePalette } from './tile-palette';

const VIEWS: readonly SegmentedOption[] = [
  { id: 'tiles', label: 'Tiles' },
  { id: 'add', label: 'Add' },
];

/** The left side of the editor: the tiles there are, or those that can be added. */
@Component({
  selector: 'cx-tile-sidebar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Segmented, TileList, TilePalette],
  host: { class: 'cx-tile-sidebar' },
  template: `
    <cx-segmented [stretch]="true" label="Show" [options]="views" [selected]="view()" (selectedChange)="view.set($event)" />
    @if (view() === 'tiles') {
      <cx-tile-list (wantsTiles)="view.set('add')" />
    } @else {
      <cx-tile-palette (carried)="carried.emit($event)" (released)="released.emit($event)" (abandoned)="abandoned.emit()" />
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-3);
      width: var(--cx-list-width);
      min-height: 0;
      padding: var(--cx-list-top) var(--cx-space-4) 0;
      border-right: 1px solid var(--cx-line);
      background: var(--cx-bg-panel);
    }
  `,
})
export class TileSidebar {
  readonly carried = output<Carried>();
  readonly released = output<Carried>();
  readonly abandoned = output<void>();

  protected readonly views = VIEWS;
  protected readonly view = signal('tiles');
}
