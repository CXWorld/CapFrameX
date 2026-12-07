import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * One number, with what it is and what it is measured in.
 *
 * A metric the capture does not allow shows a dash rather than a zero: "not measured" and "zero
 * frames per second" are different statements, and only one of them is ever true here.
 */
@Component({
  selector: 'cx-stat-tile',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-stat-tile' },
  template: `
    <p class="label">{{ label() }}</p>
    <p class="value">
      {{ display() }}
      @if (value() !== null && value() !== undefined) {
        <span class="unit">{{ unit() }}</span>
      }
    </p>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
      padding: var(--cx-space-4) var(--cx-space-6) 9px;
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .label {
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .value {
      display: flex;
      align-items: baseline;
      gap: 4px;
      margin-top: 2px;
      font-family: var(--cx-font-display);
      font-size: var(--cx-text-24);
      font-weight: var(--cx-value-weight);
      letter-spacing: -0.02em;
      line-height: 1.2;
    }

    .unit {
      color: var(--cx-text-muted);
      font-family: var(--cx-font);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-normal);
      letter-spacing: 0;
    }
  `,
})
export class StatTile {
  readonly label = input.required<string>();
  readonly value = input.required<number | null | undefined>();
  readonly unit = input('fps');

  /** How many decimals to show. The service already rounded; this only formats. */
  readonly digits = input(0);

  protected display(): string {
    const value = this.value();

    return value === null || value === undefined ? '—' : value.toFixed(this.digits());
  }
}
