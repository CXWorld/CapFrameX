import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * The workspace of a view: everything right of the rail and the context list.
 *
 * One component so every view has the same margins and the same rhythm, and so the one thing a
 * skin changes about it is changed once: where a pane has a header bar of its own (GNOME), the
 * content starts below it.
 *
 * It is a query container named `cx-workspace`. A view that lays cards side by side asks how wide
 * the workspace is, not the window: the list beside it is as wide as the user dragged it, so the
 * same window leaves a workspace of very different widths. Too short a window scrolls it.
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
      container: cx-workspace / inline-size;
    }
  `,
})
export class Workspace {}
