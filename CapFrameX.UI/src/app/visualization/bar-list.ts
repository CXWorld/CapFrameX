import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** One bar. */
export interface BarItem {
  readonly label: string;

  /** What the bar's length stands for; `null` draws no bar. */
  readonly value: number | null;

  /** How the value is written beside the bar. */
  readonly text: string;
}

/**
 * Labelled horizontal bars on one scale.
 *
 * The scale ends at a round number above the longest bar rather than at the bar itself, so the
 * longest one does not fill the row and two lists of similar values look alike.
 */
@Component({
  selector: 'cx-bar-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-bar-list', role: 'list', '[attr.aria-label]': 'label()' },
  template: `
    @for (row of rows(); track row.label) {
      <div class="row" role="listitem" [attr.aria-label]="row.label + ': ' + row.text">
        <span class="name">{{ row.label }}</span>
        <span class="track"><i [style.width.%]="row.percent"></i></span>
        <span class="value">{{ row.text }}</span>
      </div>
    }
  `,
  styles: `
    /* Dense: a list of nine rows has to stand beside cards of three at the smallest window. */
    :host {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr) auto;
      gap: 2px 10px;
      align-items: center;
      font-size: 11.5px;
      line-height: 14px;
    }

    .row {
      display: contents;
    }

    .name {
      color: var(--cx-text-muted);
      white-space: nowrap;
    }

    .track {
      height: 8px;
      border-radius: 4px;
      background: var(--cx-bg-inset);
      overflow: hidden;
    }

    i {
      display: block;
      height: 100%;
      border-radius: 4px;
      background: var(--cx-accent);
    }

    .value {
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-semibold);
      text-align: right;
    }
  `,
})
export class BarList {
  readonly items = input.required<readonly BarItem[]>();

  /** What the list shows, for a screen reader. */
  readonly label = input('Values');

  protected readonly rows = computed(() => {
    const items = this.items();
    const top = niceCeiling(Math.max(0, ...items.map((item) => item.value ?? 0)));

    return items.map((item) => ({
      ...item,
      percent: item.value === null || top === 0 ? 0 : Math.min(100, (Math.max(0, item.value) / top) * 100),
    }));
  });
}

/**
 * The next round number at or above `value`: 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6 or 8 times a power of
 * ten. 181.6 fps ends its scale at 200, 13.4 ms at 15.
 */
export function niceCeiling(value: number): number {
  if (!Number.isFinite(value) || value <= 0) {
    return 0;
  }

  const power = 10 ** Math.floor(Math.log10(value));

  for (const step of [1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10]) {
    // A hair of tolerance, so 200 itself ends at 200 and not at 250 after a rounding error.
    if (step * power >= value * (1 - 1e-12)) {
      return step * power;
    }
  }

  return 10 * power;
}
