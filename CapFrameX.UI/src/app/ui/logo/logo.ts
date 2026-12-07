import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * The CapFrameX mark: the white C and the X with its lime stroke, on the brand blue.
 *
 * Drawn rather than loaded, so it is there with the first paint and sharp at every scale. Its
 * colours are the brand's and follow neither the theme nor a skin.
 */
@Component({
  selector: 'cx-logo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-logo' },
  template: `
    <svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 32 32" role="img" aria-label="CapFrameX">
      <rect width="32" height="32" rx="7" fill="#0271f9" />
      <path
        d="M14 9.5H9.2L6 12.7v6.6l3.2 3.2H14"
        fill="none"
        stroke="#fff"
        stroke-width="2.6"
        stroke-linejoin="round"
        stroke-linecap="round"
      />
      <path d="M16.5 9.5l10 13" stroke="#fff" stroke-width="2.6" stroke-linecap="round" />
      <path d="M26.5 9.5l-10 13" stroke="#8ee53f" stroke-width="2.6" stroke-linecap="round" />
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
