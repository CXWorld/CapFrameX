import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * The CapFrameX icon: the white C and the green X on the brand blue, as on the application of 1.9.
 *
 * Traced from the master of that icon (`source/CapFrameX/Icons/CX_Concepts/Production`), which exists
 * as a picture only. Drawn rather than loaded, so it is there with the first paint and sharp at every
 * scale. Its colours are the brand's and follow neither the theme nor a skin. `public/icon.svg` is the
 * same drawing for the browser tab.
 */
@Component({
  selector: 'cx-logo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-logo' },
  template: `
    <svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 256 256" role="img" aria-label="CapFrameX">
      <rect width="256" height="256" rx="38" fill="#0271f9" />
      <g transform="translate(24.29 65.34) scale(0.20783)">
        <path
          fill="#fff"
          fill-rule="evenodd"
          d="M122.9 3.5L169.5 2.7L485.5 2.8L490.5 3.4L496.5 6.4L501.6 11.5L624.9 150.5L527.5 262.2L526.5 262.1L523.4 258.5L438.5 157.7L431.5 152.2L424.5 149.2L417.5 148.2L187.5 148.3L180.5 149.2L174.5 151.2L163.5 158.3L158.1 164.5L154.2 171.5L151.8 179.5L151.3 184.5L151.3 418.5L151.9 424.5L153.7 430.5L157.1 437.5L163.5 444.9L171.7 450.5L180.5 453.7L189.5 454.6L276.5 454.7L400.5 454.3L401.5 455L595.8 455.5L476.8 595.5L471.5 600.6L130.5 600.6L115.5 600L94.5 596.1L77.5 589.8L59.5 580L41.5 565.7L25.3 547.5L14.4 529.5L6.3 509.5L2 488.5L1.2 473.5L1.2 145.5L2.1 117.5L6.2 97.5L14.2 77.5L27.2 56.5L42.5 39.8L59.5 26.2L77.5 16.1L88.5 11.4L101.5 7.4ZM403 451.5L595.5 451L597 452.5L596.5 454L595.5 454L401.5 454L401 453.5Z"
        />
        <path
          fill="#97ef04"
          d="M776.5 3.5L778.5 2.7L971.5 2.7L974.5 2.8L976 4.5L735.4 289.5L986.1 586.5L996 598.5L995 599.5L995.5 600.2L996.5 599L997.1 600.5L816.5 600.7L799.5 600.6L799.5 599L798.5 599.9L638.5 406.6L636.7 407.5L596.5 454.4L401.1 453.5Z"
        />
      </g>
    </svg>
  `,
  styles: `
    :host {
      display: inline-flex;
    }

    svg {
      display: block;
    }
  `,
})
export class Logo {
  /** Its edge length in pixels. */
  readonly size = input(24);
}
