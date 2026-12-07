import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * A titled block.
 *
 * What it looks like is the skin's: a tinted surface with a hairline in the uniform look, a
 * borderless Adwaita card, a framed Breeze view. All of that arrives as the card tokens.
 */
@Component({
  selector: 'cx-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-card' },
  template: `
    <h4>{{ heading() }}</h4>
    <ng-content />
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-width: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    h4 {
      margin-bottom: var(--cx-space-4);
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }
  `,
})
export class Card {
  readonly heading = input.required<string>();
}
