import { A11yModule } from '@angular/cdk/a11y';
import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import { ChangeDetectionStrategy, ChangeDetectorRef, Component, computed, inject, input, signal } from '@angular/core';

import { TypedValue } from '../typed-value';

/** A colour as a design writes it: `#RRGGBB`, or `#RRGGBBAA` with how opaque it is. */
const COLOR = /^#([0-9a-f]{6})([0-9a-f]{2})?$/i;

/** The colour without its opacity, as the browser's own colour dialog takes it. */
export function solid(color: string): string {
  return `#${(COLOR.exec(color)?.[1] ?? '000000').toLowerCase()}`;
}

/** How opaque a colour is, in percent. */
export function opacityOf(color: string): number {
  const alpha = COLOR.exec(color)?.[2];

  return alpha === undefined ? 100 : Math.round((parseInt(alpha, 16) / 255) * 100);
}

/** A colour of both. */
export function colorOf(rgb: string, opacity: number): string {
  return `${solid(rgb)}${Math.round((Math.min(100, Math.max(0, opacity)) / 100) * 255)
    .toString(16)
    .padStart(2, '0')}`.toUpperCase();
}

/** What somebody typed as a colour, with or without `#`; null when it is none. */
export function typed(text: string): string | null {
  const color = `#${text.trim().replace(/^#/, '')}`;

  return COLOR.test(color) ? color.toUpperCase() : null;
}

/** Closed at the same side as it opened, so it stays in the window. */
const POSITIONS: ConnectedPosition[] = [
  { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
  { originX: 'end', originY: 'top', overlayX: 'end', overlayY: 'bottom', offsetY: -4 },
];

/**
 * A colour of a tile: what it colours, the colour, and the colour as text.
 *
 * Without one of its own a tile draws the design's default, which the empty field shows in grey. The colours the
 * design has already are offered first: a design that looks like one has few.
 */
@Component({
  selector: 'cx-color-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [A11yModule, CdkConnectedOverlay, CdkOverlayOrigin, TypedValue],
  template: `
    <span class="caption">{{ caption() }}</span>
    <button
      #origin="cdkOverlayOrigin"
      cdkOverlayOrigin
      type="button"
      class="swatch"
      aria-haspopup="dialog"
      [attr.aria-expanded]="open()"
      [attr.aria-label]="'Choose: ' + caption()"
      [disabled]="disabled()"
      (click)="toggle()"
    >
      <span [style.background]="effective()"></span>
    </button>
    <input
      #field="cxTypedValue"
      type="text"
      spellcheck="false"
      maxlength="9"
      [attr.aria-label]="caption() + ', as a hexadecimal number'"
      [placeholder]="effective()"
      [cxTypedValue]="value()"
      [disabled]="disabled()"
      (change)="type($any($event.target).value, field)"
      (keydown.enter)="$any($event.target).blur()"
    />

    <ng-template
      cdkConnectedOverlay
      [cdkConnectedOverlayOrigin]="origin"
      [cdkConnectedOverlayOpen]="open()"
      [cdkConnectedOverlayPositions]="positions"
      (overlayOutsideClick)="open.set(false)"
      (detach)="open.set(false)"
    >
      <div class="cx-menu panel" role="dialog" cdkTrapFocus [cdkTrapFocusAutoCapture]="true" [attr.aria-label]="caption()">
        <label class="line">
          Colour
          <input type="color" [value]="rgb()" (change)="pick(color($any($event.target).value, opacity()))" />
        </label>
        <label class="line">
          Opacity
          <input type="range" min="0" max="100" step="5" [value]="opacity()" (change)="pick(color(rgb(), $any($event.target).valueAsNumber))" />
          <span class="percent">{{ opacity() }} %</span>
        </label>
        @if (palette().length > 0) {
          <span class="cx-menu-label">In this design</span>
          <div class="palette">
            @for (known of palette(); track known) {
              <button type="button" class="swatch" [attr.aria-label]="known" [title]="known" (click)="pick(known)"><span [style.background]="known"></span></button>
            }
          </div>
        }
        <button type="button" class="cx-button" [disabled]="value() === null" (click)="pick(null)">Use the default</button>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: grid;
      grid-template-columns: minmax(0, 1fr) 28px 92px;
      gap: var(--cx-space-3);
      align-items: center;
      font-size: var(--cx-text-12);
    }

    /* In a second line rather than cut off: the captions are 1.x's, and some are longer than the column. */
    .caption {
      line-height: 1.25;
      overflow-wrap: anywhere;
    }

    /* A chequered ground, so a colour that lets something through looks like one. */
    .swatch {
      width: 28px;
      height: 24px;
      padding: 2px;
      border: 1px solid var(--cx-field-border);
      border-radius: 5px;
      background: repeating-conic-gradient(#9aa1ab 0% 25%, #e7eaee 0% 50%) 0 0 / 8px 8px content-box;
      cursor: pointer;
    }

    .swatch span {
      display: block;
      width: 100%;
      height: 100%;
      border-radius: 2px;
    }

    .swatch:disabled {
      opacity: 0.5;
      cursor: default;
    }

    input[type='text'] {
      width: 100%;
      min-width: 0;
      box-sizing: border-box;
      padding: 0 6px;
      font-size: var(--cx-text-11);
      font-variant-numeric: tabular-nums;
    }

    input:disabled {
      opacity: 0.55;
    }

    .panel {
      gap: var(--cx-space-4);
      width: 236px;
      padding: var(--cx-space-5);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
    }

    .line {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
    }

    .line input {
      flex: 1;
      padding: 0;
      min-width: 0;
      accent-color: var(--cx-text-accent);
    }

    input[type='color'] {
      height: 28px;
      padding: 2px;
      cursor: pointer;
    }

    .percent {
      width: 38px;
      text-align: right;
      font-variant-numeric: tabular-nums;
    }

    .panel .cx-menu-label {
      padding: 0;
    }

    .palette {
      display: grid;
      grid-template-columns: repeat(7, 1fr);
      gap: 4px;
    }

    .palette .swatch {
      width: 100%;
    }
  `,
})
export class ColorField {
  /** What it colours. */
  readonly caption = input.required<string>();

  /** The tile's own colour; null for the default. */
  readonly value = input.required<string | null>();

  /** The colour that is drawn. */
  readonly effective = input.required<string>();

  /** The colours the design has. */
  readonly palette = input<readonly string[]>([]);
  readonly disabled = input(false);

  /** Takes another colour, or the default with null; says whether the design took it. */
  readonly save = input.required<(color: string | null) => Promise<boolean>>();

  protected readonly open = signal(false);
  protected readonly positions = POSITIONS;
  protected readonly rgb = computed(() => solid(this.effective()));
  protected readonly opacity = computed(() => opacityOf(this.effective()));
  protected readonly color = colorOf;

  private readonly changes = inject(ChangeDetectorRef);

  protected toggle(): void {
    this.open.set(!this.open());

    // On the page at once: a click that comes before the page is drawn again would not find it, and leave it open.
    this.changes.detectChanges();
  }

  protected pick(color: string | null): void {
    void this.save()(color);

    if (color === null) {
      this.open.set(false);
    }
  }

  protected async type(text: string, field: TypedValue): Promise<void> {
    const color = text.trim() === '' ? null : typed(text);

    // What is no colour goes back; so does what the design refuses.
    if ((color === null && text.trim() !== '') || !(await this.save()(color))) {
      field.again();
    }
  }
}
