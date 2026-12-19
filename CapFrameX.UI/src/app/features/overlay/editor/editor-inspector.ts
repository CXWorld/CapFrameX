import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { Segmented, SegmentedOption } from '../../../ui/segmented/segmented';
import { DesignInspector } from './design-inspector';
import { OverlayEditorStore } from './editor-store';
import { TileInspector } from './tile-inspector';

const VIEWS: readonly SegmentedOption[] = [
  { id: 'tile', label: 'Tile' },
  { id: 'design', label: 'Design' },
];

/** The right side of the editor: the fields of the selected tile, or those of the design. Choosing a tile brings back its own. */
@Component({
  selector: 'cx-editor-inspector',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DesignInspector, Segmented, TileInspector],
  template: `
    <cx-segmented [stretch]="true" label="Show the fields of" [options]="views" [selected]="store.inspected()" (selectedChange)="store.inspected.set($event === 'design' ? 'design' : 'tile')" />
    <!-- Each with a place of its own to scroll, so one begins at its top whatever the other was at. -->
    @if (store.inspected() === 'design') {
      <div class="fields"><cx-design-inspector /></div>
    } @else {
      <div class="fields"><cx-tile-inspector /></div>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      min-height: 0;
    }

    .fields {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-height: 0;
      overflow-y: auto;
      scrollbar-width: thin;
    }
  `,
})
export class EditorInspector {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly views = VIEWS;
}
