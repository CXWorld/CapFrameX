import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * The workspace of a view: everything right of the rail and the context list.
 *
 * One component so every view has the same margins and the same rhythm, and so the one thing a
 * skin changes about it is changed once: where a pane has a header bar of its own (GNOME), the
 * content starts below it.
 */
@Component({
  selector: 'cx-workspace',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-workspace' },
  template: '<ng-content />',
  styles: `
    :host {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-width: 0;
      padding: calc(var(--cx-pane-header) + var(--cx-workspace-top)) 20px var(--cx-space-6);
      overflow-y: auto;
    }
  `,
})
export class Workspace {}
