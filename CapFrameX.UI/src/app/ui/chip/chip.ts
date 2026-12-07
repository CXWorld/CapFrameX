import { ChangeDetectionStrategy, Component } from '@angular/core';

/** A fact about the machine or the capture, short enough to read at a glance. */
@Component({
  selector: 'cx-chip',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-chip' },
  template: '<ng-content />',
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      height: 24px;
      padding: 0 9px;
      border: 1px solid var(--cx-chip-border);
      border-radius: var(--cx-chip-radius);
      background: var(--cx-chip-bg);
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
    }
  `,
})
export class Chip {}
