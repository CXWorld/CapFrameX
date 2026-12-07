import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** One part of the ring: how much of the whole, in per cent, and in which colour. */
export interface RingSegment {
  readonly percent: number;

  /** Any CSS colour; a token such as `var(--cx-good)` follows the theme. */
  readonly color: string;
}

/** A segment as it is drawn: a dash of the circle's circumference, starting where the last ended. */
interface Arc {
  readonly color: string;
  readonly dash: string;
  readonly offset: number;
}

/**
 * Shares of a whole, as a ring.
 *
 * The parts are drawn one after another from twelve o'clock. A part too small to see is still
 * drawn as what it is rather than rounded up to something visible: a ring that shows 0.2 % of
 * stutter as a wedge says more than was measured.
 */
@Component({
  selector: 'cx-ring',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-ring' },
  template: `
    <svg [attr.width]="size()" [attr.height]="size()" aria-hidden="true">
      <circle class="track" [attr.cx]="center()" [attr.cy]="center()" [attr.r]="radius()" [attr.stroke-width]="width()" />
      @for (arc of arcs(); track $index) {
        <circle
          [attr.cx]="center()"
          [attr.cy]="center()"
          [attr.r]="radius()"
          [attr.stroke-width]="width()"
          [attr.stroke-dasharray]="arc.dash"
          [attr.stroke-dashoffset]="arc.offset"
          [attr.transform]="'rotate(-90 ' + center() + ' ' + center() + ')'"
          [style.stroke]="arc.color"
        />
      }
    </svg>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
    }

    svg {
      display: block;
    }

    circle {
      fill: none;
    }

    .track {
      stroke: var(--cx-bg-inset);
    }
  `,
})
export class Ring {
  readonly segments = input.required<readonly RingSegment[]>();

  /** Its diameter in pixels. */
  readonly size = input(72);

  /** How thick the ring is. */
  readonly width = input(7);

  protected readonly center = computed(() => this.size() / 2);
  protected readonly radius = computed(() => (this.size() - this.width()) / 2);

  protected readonly arcs = computed<readonly Arc[]>(() => {
    const circumference = 2 * Math.PI * this.radius();
    const arcs: Arc[] = [];
    let start = 0;

    for (const segment of this.segments()) {
      const length = (circumference * Math.max(0, segment.percent)) / 100;

      if (length > 0) {
        arcs.push({ color: segment.color, dash: `${length} ${circumference}`, offset: -start });
      }

      start += length;
    }

    return arcs;
  });
}
