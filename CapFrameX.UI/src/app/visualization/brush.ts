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
  output,
  signal,
  viewChild,
} from '@angular/core';

import { Skin } from '../core/host/skin';
import { Theme } from '../core/theme/theme';
import {
  BrushGrip,
  centredWindow,
  dragWindow,
  envelope,
  gripAt,
  minimumSpan,
  overviewCeiling,
  stepWindow,
} from './brush-geometry';
import { readToken } from './chart-colors';
import { ChartWindow, domainOf, normalizeWindow, sameWindow } from './chart-window';

/** How close to an edge of the selection a press resizes rather than moves, in CSS pixels. */
const GRIP_TOLERANCE = 7;

/** How far a press may wander and still count as a click. */
const CLICK_SLOP = 3;

/** A press in progress. */
interface Drag {
  readonly grip: BrushGrip;
  readonly origin: ChartWindow;
  readonly anchor: number;
  readonly startX: number;
  moved: boolean;
}

/**
 * The overview under a chart: all of the curve, small, with the part on screen selected.
 *
 * The selection can be dragged, resized at either edge, or drawn anew by pressing beside it; a
 * click beside it moves it there. It reports every change as `viewChange` - once per frame at
 * most, because each one makes the chart above redraw - and `null` where it covers everything.
 *
 * A marked range, the analysis range, washes out the overview outside it, as the chart does.
 *
 * Drawn on its own canvas rather than as a second uPlot: it is one curve folded to one value pair
 * per pixel, and a second chart would leave its marks in the performance timeline the chart gate
 * reads.
 */
@Component({
  selector: 'cx-chart-brush',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'cx-chart-brush',
    '(pointerdown)': 'press($event)',
    '(pointermove)': 'drag($event)',
    '(pointerup)': 'release($event)',
    '(pointercancel)': 'cancel()',
  },
  template: `
    <canvas #canvas aria-hidden="true"></canvas>

    @if (washed(); as wash) {
      <span class="wash" [style.left.px]="0" [style.width.px]="wash.left"></span>
      <span class="wash" [style.left.px]="wash.right" [style.right.px]="0"></span>
    }

    <div
      class="selection"
      role="slider"
      tabindex="0"
      [attr.aria-label]="label() + ': visible part'"
      [attr.aria-valuemin]="domain()?.start"
      [attr.aria-valuemax]="domain()?.end"
      [attr.aria-valuenow]="shown()?.start"
      [attr.aria-valuetext]="describe()"
      [style.left.px]="selection().left"
      [style.width.px]="selection().right - selection().left"
      (keydown)="key($event, 'move')"
    >
      <span
        class="grip start"
        role="slider"
        tabindex="0"
        [attr.aria-label]="label() + ': start of the visible part'"
        [attr.aria-valuemin]="domain()?.start"
        [attr.aria-valuemax]="domain()?.end"
        [attr.aria-valuenow]="shown()?.start"
        (keydown)="key($event, 'start')"
      ></span>
      <span
        class="grip end"
        role="slider"
        tabindex="0"
        [attr.aria-label]="label() + ': end of the visible part'"
        [attr.aria-valuemin]="domain()?.start"
        [attr.aria-valuemax]="domain()?.end"
        [attr.aria-valuenow]="shown()?.end"
        (keydown)="key($event, 'end')"
      ></span>
    </div>
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      height: 30px;
      border-radius: 5px;
      background: var(--cx-bg-inset);
      overflow: hidden;
      touch-action: none;
      user-select: none;
      cursor: crosshair;
    }

    canvas {
      position: absolute;
      inset: 3px 0;
      width: 100%;
      height: calc(100% - 6px);
    }

    .wash {
      position: absolute;
      top: 0;
      bottom: 0;
      background: var(--cx-card-bg);
      opacity: 0.62;
      pointer-events: none;
    }

    .selection {
      position: absolute;
      top: 0;
      bottom: 0;
      min-width: 6px;
      border: 1px solid var(--cx-line-accent);
      border-radius: 5px;
      background: var(--cx-bg-accent);
      cursor: grab;
    }

    .selection:focus-visible,
    .grip:focus-visible {
      outline: 2px solid var(--cx-text-accent);
      outline-offset: -2px;
    }

    .grip {
      position: absolute;
      top: 7px;
      bottom: 7px;
      width: 3px;
      border-radius: 2px;
      background: var(--cx-text-accent);
      cursor: ew-resize;
    }

    .grip::before {
      position: absolute;
      inset: -7px -5px;
      content: '';
    }

    .grip.start {
      left: 3px;
    }

    .grip.end {
      right: 3px;
    }
  `,
})
export class ChartBrush {
  /** The x axis of the whole curve. */
  readonly x = input.required<Float64Array | readonly number[]>();

  /** The curve, one value per x; `null` where it has none. */
  readonly values = input.required<Float64Array | readonly (number | null)[]>();

  /** The part on screen; `null` is all of it. */
  readonly view = input<ChartWindow | null>(null);

  /** The analysis range, or nothing. */
  readonly range = input<ChartWindow | null>(null);

  /** What the curve is, for a screen reader. */
  readonly label = input('Overview');

  /** The unit of the x axis, for a screen reader. */
  readonly unit = input('s');

  /** The selection moved; `null` where it covers everything. */
  readonly viewChange = output<ChartWindow | null>();

  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly theme = inject(Theme);
  private readonly skin = inject(Skin);

  private readonly width = signal(0);

  /** The window while a drag is under way, ahead of the round trip through the caller. */
  private readonly dragging = signal<ChartWindow | null>(null);

  private active: Drag | null = null;
  private observer: ResizeObserver | null = null;
  private frame = 0;
  private pending: ChartWindow | null | undefined = undefined;

  protected readonly domain = computed(() => domainOf(this.x()));

  /** What the selection shows: the drag in progress, else the caller's view, else everything. */
  protected readonly shown = computed<ChartWindow | null>(() => {
    const domain = this.domain();

    return this.dragging() ?? normalizeWindow(this.view(), domain) ?? domain;
  });

  protected readonly selection = computed(() => {
    const shown = this.shown();

    return shown ? { left: this.toPixel(shown.start), right: this.toPixel(shown.end) } : { left: 0, right: 0 };
  });

  /** Where the overview is washed out: left and right of the analysis range. */
  protected readonly washed = computed(() => {
    const range = this.range();
    const domain = this.domain();

    if (!range || !domain || this.width() === 0) {
      return null;
    }

    return { left: this.toPixel(Math.max(range.start, domain.start)), right: this.toPixel(Math.min(range.end, domain.end)) };
  });

  constructor() {
    afterNextRender(() => {
      this.observer = new ResizeObserver(() => this.width.set(this.element.clientWidth));
      this.observer.observe(this.element);
      this.width.set(this.element.clientWidth);
    });

    // The curve depends on the data, the width and the colours, which follow the theme and skin.
    effect(() => {
      this.x();
      this.values();
      this.width();
      this.theme.effective();
      this.skin.name();
      this.draw();
    });

    inject(DestroyRef).onDestroy(() => {
      this.observer?.disconnect();
      cancelAnimationFrame(this.frame);
    });
  }

  protected press(event: PointerEvent): void {
    const domain = this.domain();
    const shown = this.shown();

    if (!domain || !shown || event.button !== 0) {
      return;
    }

    const px = this.pointer(event);
    const { left, right } = this.selection();
    const grip = (event.target as HTMLElement).classList.contains('grip')
      ? (event.target as HTMLElement).classList.contains('start') ? 'start' : 'end'
      : gripAt(px, left, right, GRIP_TOLERANCE);

    this.active = { grip, origin: shown, anchor: this.toValue(px), startX: px, moved: false };
    this.element.setPointerCapture(event.pointerId);
    event.preventDefault();
  }

  protected drag(event: PointerEvent): void {
    const press = this.active;
    const domain = this.domain();

    if (!press || !domain) {
      return;
    }

    const px = this.pointer(event);

    if (!press.moved && Math.abs(px - press.startX) < CLICK_SLOP) {
      return;
    }

    press.moved = true;

    const next = dragWindow(press.grip, press.origin, press.anchor, this.toValue(px), domain, minimumSpan(domain));

    this.dragging.set(next);
    this.emit(normalizeWindow(next, domain));
  }

  protected release(event: PointerEvent): void {
    const press = this.active;
    const domain = this.domain();

    this.active = null;

    if (this.element.hasPointerCapture(event.pointerId)) {
      this.element.releasePointerCapture(event.pointerId);
    }

    if (press && domain && !press.moved && press.grip === 'new') {
      // A click beside the selection brings that part of the capture into view, at the same zoom.
      this.emit(normalizeWindow(centredWindow(press.origin, press.anchor, domain), domain));
    }

    this.dragging.set(null);
  }

  protected cancel(): void {
    this.active = null;
    this.dragging.set(null);
  }

  protected key(event: KeyboardEvent, grip: 'start' | 'end' | 'move'): void {
    const domain = this.domain();
    const shown = this.shown();
    const direction = event.key === 'ArrowRight' || event.key === 'ArrowUp' ? 1 : event.key === 'ArrowLeft' || event.key === 'ArrowDown' ? -1 : 0;

    if (!domain || !shown || direction === 0) {
      return;
    }

    // A grip inside the selection would otherwise also move the selection it sits in.
    event.stopPropagation();
    event.preventDefault();

    const step = ((domain.end - domain.start) / (event.shiftKey ? 10 : 50)) * direction;

    this.emit(normalizeWindow(stepWindow(grip, shown, step, domain, minimumSpan(domain)), domain));
  }

  protected describe(): string {
    const shown = this.shown();
    const unit = this.unit();

    return shown ? `${shown.start.toFixed(1)} to ${shown.end.toFixed(1)} ${unit}` : '';
  }

  /** At most one change per frame: each one makes the chart above draw every point it shows. */
  private emit(window: ChartWindow | null): void {
    if (this.pending === undefined && sameWindow(window, normalizeWindow(this.view(), this.domain()))) {
      return;
    }

    this.pending = window;

    if (this.frame === 0) {
      this.frame = requestAnimationFrame(() => {
        this.frame = 0;

        const next = this.pending;

        this.pending = undefined;

        if (next !== undefined) {
          this.viewChange.emit(next);
        }
      });
    }
  }

  private draw(): void {
    const canvas = this.canvas().nativeElement;
    const domain = this.domain();
    const width = this.width();
    const height = canvas.clientHeight;

    if (!domain || width === 0 || height === 0) {
      return;
    }

    const ratio = window.devicePixelRatio || 1;
    const columns = Math.round(width * ratio);
    const rows = Math.round(height * ratio);

    canvas.width = columns;
    canvas.height = rows;

    const context = canvas.getContext('2d');

    if (!context) {
      return;
    }

    const { max } = envelope(this.x(), this.values(), domain, columns);
    const ceiling = overviewCeiling(max);
    const color = readToken(this.element, 'text-faint', '#7d8695');
    const y = (value: number) => rows - Math.min(1, value / ceiling) * (rows - 1);

    context.clearRect(0, 0, columns, rows);
    context.beginPath();
    context.moveTo(0, rows);

    for (let column = 0; column < columns; column++) {
      const value = max[column];

      context.lineTo(column, Number.isFinite(value) ? y(value) : rows);
    }

    context.lineTo(columns, rows);
    context.closePath();
    context.fillStyle = color;
    context.globalAlpha = 0.28;
    context.fill();

    context.globalAlpha = 0.9;
    context.lineWidth = ratio;
    context.strokeStyle = color;
    context.beginPath();

    for (let column = 0; column < columns; column++) {
      const value = max[column];

      if (Number.isFinite(value)) {
        context.lineTo(column, y(value));
      }
    }

    context.stroke();
  }

  private pointer(event: PointerEvent): number {
    return event.clientX - this.element.getBoundingClientRect().left;
  }

  private toPixel(value: number): number {
    const domain = this.domain();
    const width = this.width();

    return domain ? ((value - domain.start) / (domain.end - domain.start)) * width : 0;
  }

  private toValue(px: number): number {
    const domain = this.domain();
    const width = this.width();

    return domain && width > 0 ? domain.start + (px / width) * (domain.end - domain.start) : 0;
  }
}
