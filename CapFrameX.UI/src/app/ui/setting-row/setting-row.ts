import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * One setting: what it is on the left, its control on the right.
 *
 * Rows that follow each other inside a card are divided by a hairline, as the mockup's settings
 * draw them. The control is the caller's content and keeps its own accessible name; the row's
 * text is what a sighted user reads beside it.
 */
@Component({
  selector: 'cx-setting-row',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-setting-row' },
  template: `
    <div class="about">
      <p class="name">{{ name() }}</p>
      @if (hint()) {
        <p class="hint">{{ hint() }}</p>
      }
    </div>
    <div class="control">
      <ng-content />
    </div>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: var(--cx-space-7);
      padding: var(--cx-space-4) 0;
      border-top: 1px solid var(--cx-line);
    }

    :host(:first-of-type) {
      padding-top: 0;
      border-top: 0;
    }

    :host(:last-of-type) {
      padding-bottom: 0;
    }

    .about {
      flex: 1;
      min-width: 0;
    }

    .name {
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
    }

    .hint {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    .control {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
    }
  `,
})
export class SettingRow {
  /** What the setting is called. */
  readonly name = input.required<string>();

  /** What it does, in a sentence. */
  readonly hint = input<string>();
}
