import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  afterRenderEffect,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';

import { ChipDto } from '../../data-access/contracts';
import { Chip } from '../../ui/chip/chip';
import { AnalysisStore } from './analysis-store';

/** The gap between two chips, in CSS pixels; `--cx-space-2`. */
const GAP = 6;

/**
 * How many chips fit in one row, with room for the "+n" that stands for the rest.
 *
 * @param widths    each chip's width, in order
 * @param available the row's width
 * @param more      the width of the "+n" chip for a given n
 */
export function fitChips(widths: readonly number[], available: number, more: (hidden: number) => number, gap = GAP): number {
  const all = widths.reduce((sum, width) => sum + width, 0) + gap * Math.max(0, widths.length - 1);

  if (all <= available) {
    return widths.length;
  }

  let used = 0;

  for (let count = 0; count < widths.length; count++) {
    const next = used + (count > 0 ? gap : 0) + widths[count];

    // The chip fits only if the "+n" for everything after it still fits beside it.
    if (next + gap + more(widths.length - count - 1) > available) {
      return count;
    }

    used = next;
  }

  return widths.length;
}

/**
 * The pills under the title: hardware, the API and the presentation, the switches the capture
 * recorded.
 *
 * One row, as the mockup has it. What does not fit collapses into "+n", which names the rest in
 * its tooltip and shows them all when pressed; the row then wraps until it is pressed again.
 * Widths are measured from an invisible copy of the whole row, because a chip that is not shown
 * has no width to measure.
 */
@Component({
  selector: 'cx-analysis-chips',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Chip],
  host: { class: 'cx-analysis-chips', '[class.expanded]': 'expanded()' },
  template: `
    <div class="row">
      @for (chip of shown(); track chip.key) {
        <cx-chip [attr.title]="chip.label">{{ chip.label }}</cx-chip>
      }
      @if (hidden().length > 0) {
        <button
          type="button"
          class="more"
          [attr.title]="hiddenNames()"
          [attr.aria-label]="hidden().length + ' more: ' + hiddenNames()"
          aria-expanded="false"
          (click)="expanded.set(true)"
        >
          +{{ hidden().length }}
        </button>
      } @else if (expanded() && fits() < chips().length) {
        <button type="button" class="more" aria-expanded="true" (click)="expanded.set(false)">Less</button>
      }
    </div>

    <div #measure class="measure" aria-hidden="true">
      @for (chip of chips(); track chip.key) {
        <cx-chip>{{ chip.label }}</cx-chip>
      }
      <span class="more">+{{ chips().length }}</span>
    </div>
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      flex: none;
      min-width: 0;
    }

    .row {
      display: flex;
      flex-wrap: nowrap;
      align-items: center;
      gap: var(--cx-space-2);
      overflow: hidden;
    }

    :host(.expanded) .row {
      flex-wrap: wrap;
    }

    cx-chip {
      flex: none;
    }

    /* Drawn like a chip, so it reads as one more of them. */
    .more {
      display: inline-flex;
      flex: none;
      align-items: center;
      height: 24px;
      padding: 0 9px;
      border: 1px solid var(--cx-chip-border);
      border-radius: var(--cx-chip-radius);
      background: var(--cx-chip-bg);
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
      cursor: pointer;
    }

    button.more:hover {
      color: var(--cx-text);
    }

    .measure {
      display: flex;
      position: absolute;
      top: 0;
      left: 0;
      gap: var(--cx-space-2);
      width: max-content;
      height: 0;
      overflow: hidden;
      visibility: hidden;
      pointer-events: none;
    }
  `,
})
export class AnalysisChips {
  private readonly store = inject(AnalysisStore);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly measure = viewChild.required<ElementRef<HTMLElement>>('measure');

  protected readonly chips = computed<readonly ChipDto[]>(() => this.store.chips());

  /** Whether every chip is shown, the row wrapping. */
  protected readonly expanded = signal(false);

  private readonly available = signal(0);
  private readonly widths = signal<readonly number[]>([]);
  private readonly moreWidths = signal(32);

  /** How many chips fit in one row. */
  protected readonly fits = computed(() => {
    const widths = this.widths();

    if (widths.length !== this.chips().length || this.available() === 0) {
      return this.chips().length;
    }

    const more = this.moreWidths();

    return fitChips(widths, this.available(), () => more);
  });

  protected readonly shown = computed(() => (this.expanded() ? this.chips() : this.chips().slice(0, this.fits())));
  protected readonly hidden = computed(() => (this.expanded() ? [] : this.chips().slice(this.fits())));
  protected readonly hiddenNames = computed(() => this.hidden().map((chip) => chip.label).join(', '));

  constructor() {
    afterNextRender(() => {
      const observer = new ResizeObserver(() => this.available.set(this.element.clientWidth));

      observer.observe(this.element);
      this.available.set(this.element.clientWidth);
      this.destroyRef.onDestroy(() => observer.disconnect());
    });

    // The copy is drawn with the chips; reading it after the render that drew them is reading
    // what they will be.
    afterRenderEffect({
      read: () => {
        this.chips();

        const children = Array.from(this.measure().nativeElement.children) as HTMLElement[];
        const more = children.pop();

        this.widths.set(children.map((child) => child.getBoundingClientRect().width));
        this.moreWidths.set(more?.getBoundingClientRect().width ?? 32);
      },
    });
  }
}
