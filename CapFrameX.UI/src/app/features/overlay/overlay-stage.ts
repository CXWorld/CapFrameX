import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Subscription } from 'rxjs';

import { Capabilities } from '../../core/service/capabilities';
import { OverlayClient } from '../../data-access/overlay-client';
import { OverlayPreviewLayoutDto, OverlayPreviewRequest } from '../../data-access/overlay-contracts';
import { Icon } from '../../ui/icon/icon';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { BACKDROP_STYLES } from './overlay-backdrop';
import { Size, pictureFor } from './overlay-geometry';
import { OverlayEntry, reasonOf } from './overlay-store';
import { PreviewReadings } from './preview-readings';

/** The shortest time from one picture of the moving preview to the next. */
const PICTURE_INTERVAL_MS = 100;

/** How long after a question the service did not answer it is asked again. */
const RETRY_MS = 3000;

/** What stays free around the design, in CSS pixels. */
const PADDING = 16;

const BACKDROPS: readonly SegmentedOption[] = [
  { id: 'dark', label: 'Dark' },
  { id: 'bright', label: 'Bright' },
  { id: 'checker', label: 'Checker' },
];

const READINGS: readonly SegmentedOption[] = [
  { id: 'sample', label: 'Sample' },
  { id: 'stress', label: 'Stress' },
  { id: 'live', label: 'This PC' },
];

/** Where the design lies in the stage, for what is laid over it. */
export interface StageGeometry extends Size {
  /** CSS pixels per pixel the overlay has in a game as high as 1080 lines, at 100 %. */
  readonly unit: number;
}

/** A design that is being edited, in place of a saved one. */
export interface EditedDesign {
  readonly id: string;
  readonly revision: number;
}

/** What a preview shows, apart from the moment it shows. */
interface Scene {
  readonly design: { readonly profileId: string } | { readonly editorId: string };
  readonly revision: string;
  readonly zoomPercent: number;
  readonly box: Size;
  readonly density: number;
  readonly rows: boolean;
}

/**
 * The design looked at, drawn by the service with the overlay's own renderer: with sample readings, with those of a PC that
 * overheats, or with what this PC reads now.
 *
 * A pixel of the picture is a pixel of the display, so a design that fits is as large as it is in
 * a game on this display; one that does not is drawn smaller, and the line below says by how much.
 *
 * Moving: picture after picture, each asked for once the last one is on the screen and not more
 * often than ten times a second, so a slow service gets fewer questions rather than a queue. The
 * pictures stop while the window is hidden, and for somebody who asked their system for less
 * motion they do not start by themselves.
 *
 * The editor of a design lays its handles over the picture: what is put into the stage with
 * `cxStageLayer` lies exactly on the design, and {@link geometry} says how large that is.
 */
@Component({
  selector: 'cx-overlay-stage',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Segmented],
  host: { class: 'cx-overlay-stage' },
  template: `
    <div #box class="box" [attr.data-backdrop]="backdrop()">
      <canvas #canvas role="img" [class.gone]="problem() !== null" [attr.aria-label]="'Preview of ' + entry().name + (rows() ? ' as rows of text' : '') + (live() ? ' with the readings of this PC' : ' with sample readings')"></canvas>
      @if (problem(); as problem) {
        <p class="problem" role="status">{{ problem }}</p>
      }
      <ng-content select="[cxStageLayer]" />
    </div>

    <div class="tools">
      <button
        type="button"
        class="cx-icon-button"
        [disabled]="problem() !== null"
        [attr.aria-label]="playing() ? 'Pause the preview' : 'Play the preview'"
        [attr.title]="playing() ? 'Pause the preview' : 'Play the preview'"
        (click)="playing.set(!playing())"
      >
        <cx-icon [name]="playing() ? 'player-pause' : 'player-play'" [size]="15" />
      </button>
      <cx-segmented label="What the overlay lies on" [options]="backdrops" [selected]="backdrop()" (selectedChange)="backdrop.set($event)" />
      <cx-segmented label="Readings" [options]="kinds" [selected]="readings.chosen()" (selectedChange)="readings.choose($event)" />
      <span class="said">
        @if (live() && game() !== undefined) {
          <span class="game">{{ game() ? 'With the frames of ' + game() : 'No game is running: its values stay empty' }}</span>
        }
        <span class="size">{{ size() }}</span>
      </span>
    </div>
  `,
  styles: [
    BACKDROP_STYLES,
    `
      :host {
        display: flex;
        flex-direction: column;
        gap: var(--cx-space-4);
        min-width: 0;
      }

      .box {
        display: grid;
        flex: 1;
        place-items: center;
        min-height: 220px;
        border: 1px solid var(--cx-card-border);
        border-radius: var(--cx-card-radius);
        overflow: hidden;
        /* What is in it never says how large it is: the picture is made for the box. */
        contain: size;
      }

      canvas,
      .problem,
      ::ng-deep [cxStageLayer] {
        grid-area: 1 / 1;
      }

      canvas {
        display: block;
      }

      canvas.gone {
        visibility: hidden;
      }

      .problem {
        max-width: 420px;
        margin: var(--cx-space-7);
        padding: var(--cx-space-4) var(--cx-space-6);
        border-radius: var(--cx-radius);
        background: rgb(10 13 18 / 0.78);
        color: #e7ebf2;
        font-size: var(--cx-text-12);
        line-height: 1.5;
        text-align: center;
      }

      .tools {
        display: flex;
        flex: none;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--cx-space-3) var(--cx-space-5);
        min-height: 28px;
      }

      .cx-icon-button:disabled {
        opacity: 0.4;
        cursor: default;
      }

      .said {
        display: flex;
        flex-wrap: wrap;
        justify-content: flex-end;
        gap: 0 var(--cx-space-5);
        margin-left: auto;
        color: var(--cx-text-muted);
        font-size: var(--cx-text-11);
      }

      .size {
        font-variant-numeric: tabular-nums;
        white-space: nowrap;
      }
    `,
  ],
})
export class OverlayStage {
  private readonly client = inject(OverlayClient);
  private readonly capabilities = inject(Capabilities);

  private readonly box = viewChild.required<ElementRef<HTMLElement>>('box');
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');

  readonly entry = input.required<OverlayEntry>();

  /** The overlay's size in percent. */
  readonly zoomPercent = input.required<number>();

  /** Whether the overlay is what RTSS makes of the design: then the preview is that, too. */
  readonly rows = input(false);

  /** The design as it is being edited; without one the saved design is shown. */
  readonly edited = input<EditedDesign | null>(null);

  /** How large the design is drawn; null while it is not. */
  readonly geometry = computed<StageGeometry | null>(() => {
    const layout = this.layout();
    const measured = this.measured();

    if (!layout || !measured) {
      return null;
    }

    const pixel = measured.width / pictureFor(measured, measured.density).width;

    return {
      width: whole(layout.panel.width) * pixel,
      height: whole(layout.panel.height) * pixel,
      unit: layout.scale * (zoomOf(this.zoomPercent()) / 100) * pixel,
    };
  });

  protected readonly backdrops = BACKDROPS;
  protected readonly backdrop = signal('dark');
  protected readonly kinds = READINGS;
  protected readonly readings = inject(PreviewReadings);
  protected readonly live = computed(() => this.readings.chosen() === 'live');

  /** The game of the last live picture; null without one, undefined before the first picture. */
  protected readonly game = signal<string | null | undefined>(undefined);

  protected readonly playing = signal(!prefersLessMotion());

  /** Why there is no picture. */
  protected readonly problem = signal<string | null>(null);

  private readonly measured = signal<(Size & { readonly density: number }) | null>(null);
  private readonly layout = signal<OverlayPreviewLayoutDto | null>(null);

  private readonly scene = computed<Scene | null>(
    () => {
      const measured = this.measured();
      const entry = this.entry();
      const edited = this.edited();
      const design = edited ? { editorId: edited.id } : { profileId: entry.id };

      return measured && this.capabilities.available('overlay.preview')
        ? { design, revision: edited ? String(edited.revision) : entry.revision, zoomPercent: this.zoomPercent(), box: measured, density: measured.density, rows: this.rows() }
        : null;
    },
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );

  /** "360 × 680 px, shown at 72 %": the size in a game as high as 1080 lines, and how much of it fits here. That of rows of text only RTSS knows. */
  protected readonly size = computed(() => {
    const layout = this.layout();

    if (!layout) {
      return '';
    }

    if (this.rows()) {
      return 'In the game as large as the font of RTSS';
    }

    const pixels = `${whole(layout.panel.width / layout.scale)} × ${whole(layout.panel.height / layout.scale)} px`;

    return layout.scale < 0.995 ? `${pixels}, shown at ${Math.round(layout.scale * 100)} %` : pixels;
  });

  /** Raised with every restart, so what belongs to an older one is not shown. */
  private generation = 0;
  private request: Subscription | null = null;
  private timer: ReturnType<typeof setTimeout> | null = null;

  /** What to ask for, but for the readings and the moment; nothing until the design was measured. */
  private picture: Omit<OverlayPreviewRequest, 'time' | 'stress' | 'live'> | null = null;

  /** The moment the preview shows, in seconds; it goes on from where it was paused. */
  private time = 0;

  constructor() {
    const destroyed = inject(DestroyRef);

    afterNextRender(() => {
      const observer = new ResizeObserver(() => this.measure());
      const visibility = () => {
        if (!document.hidden && this.playing()) {
          this.draw();
        }
      };

      observer.observe(this.box().nativeElement);
      document.addEventListener('visibilitychange', visibility);
      destroyed.onDestroy(() => {
        observer.disconnect();
        document.removeEventListener('visibilitychange', visibility);
      });
    });

    destroyed.onDestroy(() => this.stop());

    // Another design, another size of it or of the window: measured first, then drawn.
    effect(() => {
      const scene = this.scene();
      const known = this.capabilities.known();

      untracked(() => {
        this.stop();

        if (scene) {
          this.open(scene);
        } else if (known && !this.capabilities.available('overlay.preview')) {
          this.problem.set(this.capabilities.reason('overlay.preview') ?? 'This service cannot draw a preview of an overlay.');
        }
      });
    });

    // Other readings, or going on after a pause: the same scene.
    effect(() => {
      this.readings.chosen();
      this.playing();

      untracked(() => {
        this.game.set(undefined);
        this.draw();
      });
    });
  }

  private measure(): void {
    const box = this.box().nativeElement;
    const width = box.clientWidth - 2 * PADDING;
    const height = box.clientHeight - 2 * PADDING;

    this.measured.set(width > 0 && height > 0 ? { width, height, density: window.devicePixelRatio || 1 } : null);
  }

  private stop(): void {
    this.generation++;
    this.request?.unsubscribe();
    this.request = null;

    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }

  /** Asks how the design lies in the box, which is also where a design that cannot be drawn is found out. */
  private open(scene: Scene): void {
    const room = pictureFor(scene.box, scene.density);
    const zoomPercent = zoomOf(scene.zoomPercent);
    const kind = scene.rows ? { rows: true } : {};

    this.picture = null;
    this.request = this.client.layout({ ...scene.design, ...kind, zoomPercent, ...room }).subscribe({
      next: (layout) => {
        this.request = null;
        this.layout.set(layout);
        this.problem.set(null);
        this.picture = { ...scene.design, ...kind, zoomPercent, ...sidesFor(layout, room) };
        this.draw();
      },
      error: (failure: unknown) => this.fail(failure),
    });
  }

  /** Draws the scene as it is now, and goes on from there while the preview plays. */
  private draw(): void {
    const picture = this.picture;
    const measured = this.measured();

    if (!picture || !measured) {
      return;
    }

    this.stop();

    const generation = this.generation;
    const began = performance.now();

    const readings = this.live() ? { live: true } : { stress: this.readings.chosen() === 'stress', time: this.time };

    this.request = this.client.picture({ ...picture, ...readings }).subscribe({
      next: ({ png, game }) => {
        void createImageBitmap(png).then(
          (bitmap) => {
            if (generation === this.generation) {
              this.game.set(game);
              this.paint(bitmap, measured);
              this.next(began);
            }

            bitmap.close();
          },
          (failure: unknown) => this.fail(failure),
        );
      },
      error: (failure: unknown) => this.fail(failure),
    });
  }

  private next(began: number): void {
    // A hidden window goes on when it is shown again.
    if (this.playing() && !document.hidden) {
      this.timer = setTimeout(
        () => {
          this.time += (performance.now() - began) / 1000;
          this.draw();
        },
        Math.max(0, PICTURE_INTERVAL_MS - (performance.now() - began)),
      );
    }
  }

  private paint(bitmap: ImageBitmap, box: Size & { readonly density: number }): void {
    const canvas = this.canvas().nativeElement;
    const room = pictureFor(box, box.density);

    if (canvas.width !== bitmap.width || canvas.height !== bitmap.height) {
      canvas.width = bitmap.width;
      canvas.height = bitmap.height;
    }

    canvas.style.width = `${(bitmap.width * box.width) / room.width}px`;

    const context = canvas.getContext('2d');

    context?.clearRect(0, 0, bitmap.width, bitmap.height);
    context?.drawImage(bitmap, 0, 0);
  }

  private fail(failure: unknown): void {
    this.request = null;
    this.layout.set(null);
    this.problem.set(failure instanceof HttpErrorResponse ? reasonOf(failure) : 'The preview cannot be shown.');

    // A service that is not there comes back; a design it refuses stays refused.
    if (failure instanceof HttpErrorResponse && failure.status === 0) {
      this.timer = setTimeout(() => {
        const scene = this.scene();

        if (scene) {
          this.open(scene);
        }
      }, RETRY_MS);
    }
  }
}

/**
 * The sides to name for a picture that is no larger than the design: the one the design fills, or
 * none where it fits at its own size.
 */
function sidesFor(layout: OverlayPreviewLayoutDto, room: Size): { width?: number; height?: number } {
  if (layout.scale >= 1) {
    return {};
  }

  return room.width / layout.panel.width < room.height / layout.panel.height ? { width: room.width } : { height: room.height };
}

/** A length as the pixels it covers; the layout is rounded to hundredths. */
function whole(length: number): number {
  return Math.ceil(length - 0.05);
}

/** A size the service draws previews at. */
function zoomOf(percent: number): number {
  return Math.min(300, Math.max(50, Math.round(percent)));
}

function prefersLessMotion(): boolean {
  return typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
}
