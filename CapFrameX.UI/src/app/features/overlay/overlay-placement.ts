import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, debounceTime, map, switchMap } from 'rxjs';

import { Capabilities } from '../../core/service/capabilities';
import { OverlayClient } from '../../data-access/overlay-client';
import { OVERLAY_LIMITS, OverlayAnchorName, OverlayPreviewLayoutDto, OverlaySettingsDto, OverlaySettingsPatch } from '../../data-access/overlay-contracts';
import { Segmented } from '../../ui/segmented/segmented';
import { Switch } from '../../ui/switch/switch';
import { BACKDROP_STYLES } from './overlay-backdrop';
import { ANCHORS, SCREENS, Size, placeOn, sizeOn, zoomOn } from './overlay-geometry';
import { OverlayEntry, OverlayStore } from './overlay-store';
import { TypedValue } from './typed-value';

/** The design as it lies on the small screen. */
interface Placed {
  readonly url: string;
  readonly layout: OverlayPreviewLayoutDto;

  /** Its own size at the zoom of that screen. */
  readonly own: Size;
}

/**
 * Size and place of the overlay, with a small screen that shows what they come to.
 *
 * They are settings and not part of a design, as in CapFrameX 1.x: every overlay takes them. The
 * small screen has the design looked at on it, in its true size against a game's picture of the
 * resolution chosen below it, at the corner and the distance the game would show it at; a change
 * is seen there before any game runs.
 *
 * A field is sent when it is left, a slider when it is let go; what the service refuses goes back.
 */
@Component({
  selector: 'cx-overlay-placement',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Segmented, Switch, TypedValue],
  host: { class: 'cx-overlay-placement' },
  template: `
    <h4>Size and position</h4>
    <p class="about">For every overlay, whichever design it shows.</p>

    <div
      class="screen"
      data-backdrop="dark"
      role="img"
      [attr.aria-label]="screenLabel()"
      [style.aspect-ratio]="screen().width + ' / ' + screen().height"
    >
      @if (placed(); as placed) {
        <img
          alt=""
          [src]="placed.url"
          [style.left.%]="box()?.x"
          [style.top.%]="box()?.y"
          [style.width.%]="box()?.width"
          [style.height.%]="box()?.height"
        />
      }
    </div>
    <cx-segmented [stretch]="true" label="Resolution of the game's picture" [options]="screens()" [selected]="screen().id" (selectedChange)="chosenScreen.set($event)" />

    <div class="place">
      <div class="anchors" role="radiogroup" aria-label="Corner">
        @for (anchor of anchors; track anchor.id) {
          <button
            type="button"
            role="radio"
            [class]="anchor.id"
            [class.on]="anchor.id === settings().anchor"
            [attr.aria-checked]="anchor.id === settings().anchor"
            [attr.aria-label]="anchor.label"
            [attr.title]="anchor.label"
            [attr.tabindex]="anchor.id === settings().anchor ? 0 : -1"
            [disabled]="!store.hasPlacement()"
            (click)="place({ anchor: anchor.id })"
            (keydown.arrowright)="step(1, $event)"
            (keydown.arrowdown)="step(1, $event)"
            (keydown.arrowleft)="step(-1, $event)"
            (keydown.arrowup)="step(-1, $event)"
          ></button>
        }
      </div>
      <label class="field">
        <span>X</span>
        <input
          #side="cxTypedValue"
          type="number"
          min="0"
          [attr.max]="limits.maximumMargin"
          aria-label="Distance from the side in pixels"
          [cxTypedValue]="settings().marginX"
          [disabled]="!store.hasPlacement()"
          (change)="number($any($event.target).valueAsNumber, 'marginX', side)"
          (keydown.enter)="$any($event.target).blur()"
        />
      </label>
      <label class="field">
        <span>Y</span>
        <input
          #edge="cxTypedValue"
          type="number"
          min="0"
          [attr.max]="limits.maximumMargin"
          aria-label="Distance from the top or bottom in pixels"
          [cxTypedValue]="settings().marginY"
          [disabled]="!store.hasPlacement()"
          (change)="number($any($event.target).valueAsNumber, 'marginY', edge)"
          (keydown.enter)="$any($event.target).blur()"
        />
      </label>
    </div>

    <div class="zoom">
      <span aria-hidden="true">Size</span>
      <input
        type="range"
        step="5"
        aria-label="Size in percent"
        [attr.min]="limits.minimumZoom"
        [attr.max]="limits.maximumZoom"
        [value]="settings().zoomPercent"
        [disabled]="!store.hasPlacement()"
        (input)="draft.set($any($event.target).valueAsNumber)"
        (change)="zoomed()"
      />
      <span class="value">{{ settings().zoomPercent }} %</span>
    </div>

    <span class="option">
      <cx-switch
        label="Scale with resolution"
        [checked]="settings().scaleWithResolution"
        [disabled]="!store.hasPlacement()"
        (checkedChange)="place({ scaleWithResolution: $event })"
      />
      <span>
        Scale with resolution
        <span class="hint">The same share of the screen in 1080p and 4K.</span>
      </span>
    </span>
  `,
  styles: [
    BACKDROP_STYLES,
    `
      :host {
        display: flex;
        flex-direction: column;
        gap: var(--cx-space-4);
        min-width: 0;
        padding: var(--cx-space-5) var(--cx-space-6);
        border: 1px solid var(--cx-card-border);
        border-radius: var(--cx-card-radius);
        background: var(--cx-card-bg);
        box-shadow: var(--cx-card-shadow);
      }

      h4 {
        color: var(--cx-heading-color);
        font-size: var(--cx-heading-size);
        font-weight: var(--cx-heading-weight);
        letter-spacing: var(--cx-heading-spacing);
        text-transform: var(--cx-heading-transform);
      }

      .about {
        margin-top: calc(-1 * var(--cx-space-2));
        color: var(--cx-text-muted);
        font-size: 11.5px;
      }

      .screen {
        position: relative;
        border-radius: 4px;
        outline: 1px solid var(--cx-line-strong);
        overflow: hidden;
      }

      /* A full-width design is stretched here, which the renderer in the game does tile by tile: at
         this size it is the place that can be seen, not the difference. */
      .screen img {
        position: absolute;
      }

      .place {
        display: grid;
        grid-template-columns: 78px minmax(0, 1fr) minmax(0, 1fr);
        gap: var(--cx-space-4);
        align-items: end;
      }

      /* The corners of a screen, each the button that puts the overlay there. */
      .anchors {
        display: grid;
        grid-template: 'tl tc tr' 1fr 'bl . br' 1fr / 1fr 1fr 1fr;
        gap: 3px;
        height: 44px;
        padding: 3px;
        border: 1px solid var(--cx-line-strong);
        border-radius: var(--cx-radius-sm);
        background: var(--cx-bg-inset);
      }

      .anchors button {
        padding: 0;
        border: 0;
        border-radius: 3px;
        background: var(--cx-hover-strong);
        cursor: pointer;
      }

      .anchors button:hover:not(:disabled) {
        background: var(--cx-line-strong);
      }

      .anchors button.on {
        background: var(--cx-accent);
      }

      .anchors button:disabled {
        cursor: default;
        opacity: 0.5;
      }

      .topLeft {
        grid-area: tl;
      }

      .topCenter {
        grid-area: tc;
      }

      .topRight {
        grid-area: tr;
      }

      .bottomLeft {
        grid-area: bl;
      }

      .bottomRight {
        grid-area: br;
      }

      .field {
        display: flex;
        flex-direction: column;
        gap: 4px;
        min-width: 0;
        color: var(--cx-text-muted);
        font-size: var(--cx-text-11);
      }

      .field input {
        width: 100%;
        text-align: right;
      }

      .zoom {
        display: grid;
        grid-template-columns: auto minmax(0, 1fr) 44px;
        gap: var(--cx-space-4);
        align-items: center;
        color: var(--cx-text-muted);
        font-size: var(--cx-text-12);
      }

      .zoom input {
        width: 100%;
        height: 20px;
        padding: 0;
        /* Not the accent itself: on a dark surface the browser finds that one too dark and draws a
           white track beside it. */
        accent-color: var(--cx-text-accent);
        cursor: pointer;
      }

      .value {
        font-variant-numeric: tabular-nums;
        text-align: right;
      }

      .option {
        display: flex;
        align-items: flex-start;
        gap: var(--cx-space-4);
        font-size: var(--cx-text-12);
      }

      .hint {
        display: block;
        color: var(--cx-text-muted);
        font-size: 11.5px;
      }
    `,
  ],
})
export class OverlayPlacement {
  protected readonly store = inject(OverlayStore);
  private readonly client = inject(OverlayClient);
  private readonly capabilities = inject(Capabilities);

  readonly entry = input.required<OverlayEntry>();

  protected readonly anchors = ANCHORS;
  protected readonly limits = OVERLAY_LIMITS;

  /** The size while the slider is held. */
  protected readonly draft = signal<number | null>(null);

  protected readonly settings = computed<OverlaySettingsDto>(() => {
    const draft = this.draft();

    return draft === null ? this.store.placement() : { ...this.store.placement(), zoomPercent: draft };
  });

  /** The size the rest of the view shows the design at. */
  readonly zoomPercent = computed(() => this.settings().zoomPercent);

  protected readonly chosenScreen = signal<string | null>(null);

  /** The resolutions to choose from; that of the game the overlay is in, once it is known. */
  protected readonly screens = computed(() => {
    const state = this.store.state();

    return state?.width && state.height ? [{ id: 'game', label: 'Game', width: state.width, height: state.height }, ...SCREENS] : SCREENS;
  });

  protected readonly screen = computed(() => {
    const screens = this.screens();

    return screens.find((screen) => screen.id === this.chosenScreen()) ?? screens[0];
  });

  protected readonly screenLabel = computed(() => {
    const screen = this.screen();
    const place = ANCHORS.find((anchor) => anchor.id === this.settings().anchor)?.label.toLowerCase();

    return `${this.entry().name} on a picture of ${screen.width} × ${screen.height} pixels, ${place}`;
  });

  protected readonly placed = signal<Placed | null>(null);

  /** Where the design lies on the screen, in percent of it. */
  protected readonly box = computed(() => {
    const placed = this.placed();

    if (!placed) {
      return null;
    }

    const screen = this.screen();
    const settings = this.settings();
    const size = sizeOn(placed.layout, placed.own, settings, screen);
    const at = placeOn(placed.layout, size, settings, screen);

    return {
      x: (100 * at.x) / screen.width,
      y: (100 * at.y) / screen.height,
      width: (100 * size.width) / screen.width,
      height: (100 * size.height) / screen.height,
    };
  });

  /** What the picture on the screen depends on: the design, and the size it is built at. */
  private readonly wanted = computed(
    () => {
      const entry = this.entry();

      return this.capabilities.available('overlay.preview')
        ? { id: entry.id, revision: entry.revision, zoomPercent: zoomOn(this.settings(), this.screen()), rows: this.store.asRows() }
        : null;
    },
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );

  constructor() {
    toObservable(this.wanted)
      .pipe(
        // A slider on the way sends its last value only.
        debounceTime(60),
        switchMap((wanted) => {
          if (!wanted) {
            return EMPTY;
          }

          const design = { profileId: wanted.id, zoomPercent: wanted.zoomPercent, ...(wanted.rows ? { rows: true } : {}) };

          return this.client.layout(design).pipe(
            switchMap((layout) =>
              this.client.preview(design).pipe(
                switchMap((blob) => decode(blob)),
                map(({ url, size }): Placed => ({ url, layout, own: ownSize(size, layout) })),
              ),
            ),
            // The preview beside it says what is wrong.
            catchError(() => EMPTY),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((placed) => this.show(placed));

    inject(DestroyRef).onDestroy(() => this.show(null));
  }

  /** Changes a setting; one the service refuses stays as it is, and the error surface says why. */
  protected async place(patch: OverlaySettingsPatch): Promise<void> {
    try {
      await this.store.place(patch);
    } catch {
      // Said already.
    }
  }

  /** Moves the choice of the corner with the arrow keys, as a radio group does. */
  protected step(by: number, event: Event): void {
    const current = ANCHORS.findIndex((anchor) => anchor.id === this.settings().anchor);
    const next = ANCHORS[(current + by + ANCHORS.length) % ANCHORS.length];
    const group = (event.currentTarget as HTMLElement).parentElement;

    event.preventDefault();
    group?.querySelector<HTMLElement>(`.${next.id}`)?.focus();
    void this.place({ anchor: next.id as OverlayAnchorName });
  }

  /** Sends a margin; what is no number, or refused, goes back to what is set. */
  protected async number(value: number, field: 'marginX' | 'marginY', typed: TypedValue): Promise<void> {
    try {
      if (!Number.isInteger(value)) {
        throw new Error('not a whole number');
      }

      await this.store.place({ [field]: value });
    } catch {
      typed.again();
    }
  }

  /** The slider was let go. */
  protected async zoomed(): Promise<void> {
    const zoomPercent = this.draft();

    if (zoomPercent !== null) {
      await this.place({ zoomPercent });
      this.draft.set(null);
    }
  }

  private show(placed: Placed | null): void {
    const shown = this.placed();

    this.placed.set(placed);

    if (shown) {
      URL.revokeObjectURL(shown.url);
    }
  }
}

/** The address of a picture and its size, once the browser can show it: the one before it stays until then. */
async function decode(blob: Blob): Promise<{ url: string; size: Size }> {
  const url = URL.createObjectURL(blob);
  const image = new Image();

  try {
    image.src = url;
    await image.decode();

    return { url, size: { width: image.naturalWidth, height: image.naturalHeight } };
  } catch (failure) {
    URL.revokeObjectURL(url);
    throw failure;
  }
}

/** The size of the design: the picture's, but where the service had to draw a huge one smaller. */
function ownSize(picture: Size, layout: OverlayPreviewLayoutDto): Size {
  return { width: picture.width / layout.scale, height: picture.height / layout.scale };
}
