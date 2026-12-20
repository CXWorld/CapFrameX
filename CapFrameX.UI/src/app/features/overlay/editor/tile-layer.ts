import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, signal } from '@angular/core';

import { Frame, OverlayGesture, OverlayGuideDto, OverlayNewTileDto, OverlaySnapDto } from '../../../data-access/overlay-editor-client';
import { StageGeometry } from '../overlay-stage';
import { OverlayEditorStore } from './editor-store';
import { around, hit, originOf, sameFrame, shown, tileAt, tileName } from './tiles';

/** From how far away another tile catches a moved one, in pixels of the screen: as far as in CapFrameX 1.x. */
const CATCH_PIXELS = 6;

/** How far the pointer moves before it drags. */
const DRAG_PIXELS = 4;

/** The grid is drawn no finer than this. */
const FINEST_GRID_PIXELS = 8;

/** Something that is brought into the design: from the palette, or a file from another window. */
export interface Guest {
  readonly tile: OverlayNewTileDto;

  /** What it can take the place of, instead of becoming a tile: a reading, a text or a picture. */
  readonly replaces?: 'number' | 'text' | 'picture';
}

/** Where the pointer is, and whether it places freely. */
export type Pointer = Pick<MouseEvent, 'clientX' | 'clientY' | 'altKey'>;

/** A tile that is being moved or resized, or brought. */
interface Gesture {
  readonly kind: OverlayGesture;

  /** The tile; of a new one the container it goes to. */
  path: string;

  /** All tiles that are moved; none where an edge is dragged or a new tile brought. */
  readonly paths: readonly string[];

  /** The new tile. */
  readonly tile?: OverlayNewTileDto;

  /** Where the tile was, or the box around several, in units of its level. */
  readonly from: Frame;
  readonly startX: number;
  readonly startY: number;
  readonly pointerId: number;
  dragging: boolean;

  /** Let go: it lands, whatever is pressed now. */
  dropped: boolean;

  /** What a press does that does not become a drag. */
  readonly click?: () => void;

  /** Where the pointer has the tile, in which container it is to go, and with which keys. */
  wanted: { readonly frame: Frame; readonly parent?: string; readonly copy: boolean; readonly free: boolean };

  /** What the service is being asked, and whether the pointer has moved on since. */
  asking: Promise<void> | null;
  stale: boolean;
}

/**
 * What lies over the picture of a design being edited: the selected tile with its handles, the grid, and while a tile
 * is moved or resized the outline of where it will land, with the lines that show why there.
 *
 * The service decides where a tile lands - the same rules as in CapFrameX 1.x, and the same answer the drop then takes.
 * It is asked again whenever the last answer is there and the pointer has moved on, so a slow service makes the outline
 * lag and never a queue. The design itself changes with the drop alone.
 *
 * Pointer: click selects, with Ctrl one more or one less, a double click on a container enters it, a drag moves all that
 * is selected, with Ctrl it leaves a copy, with Alt other tiles do not catch. Over a container a tile goes into it, over
 * the way back above the list out of its own. Keyboard: the arrows move by one unit, with Shift by a cell of the grid.
 */
@Component({
  selector: 'cx-tile-layer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    cxStageLayer: '',
    role: 'application',
    tabindex: '0',
    'aria-label': 'Tiles of the design',
    'aria-describedby': 'cx-tile-layer-keys',
    '[style.width.px]': 'geometry().width',
    '[style.height.px]': 'geometry().height',
    '[class.dragging]': 'landing() !== null',
    '(pointerdown)': 'press($event)',
    '(pointermove)': 'move($event)',
    '(pointerup)': 'drop($event)',
    '(pointercancel)': 'lose()',
    '(pointerleave)': 'hovered.set(null)',
    '(dblclick)': 'enter($event)',
    '(keydown)': 'key($event)',
    '(window:keydown)': 'modifier($event)',
    '(window:keyup)': 'modifier($event)',
  },
  template: `
    @if (field(); as field) {
      <div class="field" [class.nested]="store.level() !== ''" [style.left.px]="field.x" [style.top.px]="field.y" [style.width.px]="field.width" [style.height.px]="field.height">
        @if (cell(); as cell) {
          <div class="grid" [style.background-size]="cell + 'px ' + cell + 'px'"></div>
        }
      </div>
    }
    @if (hoveredBox(); as box) {
      <div class="hovered" [style.left.px]="box.x" [style.top.px]="box.y" [style.width.px]="box.width" [style.height.px]="box.height"></div>
    }
    @for (box of otherBoxes(); track $index) {
      <div class="selected too" [style.left.px]="box.x" [style.top.px]="box.y" [style.width.px]="box.width" [style.height.px]="box.height"></div>
    }
    @if (selectedBox(); as box) {
      <div class="selected" [class.locked]="!store.canEdit()" [style.left.px]="box.x" [style.top.px]="box.y" [style.width.px]="box.width" [style.height.px]="box.height">
        @if (store.canEdit() && !store.several() && landing() === null) {
          <span class="handle width" data-handle="width"></span>
          @if (!store.selected()!.fixedHeight) {
            <span class="handle height" data-handle="height"></span>
          }
        }
      </div>
    }
    @if (replacedBox(); as replaced) {
      <div class="landing" [style.left.px]="replaced.box.x" [style.top.px]="replaced.box.y" [style.width.px]="replaced.box.width" [style.height.px]="replaced.box.height">
        <span class="hint">{{ replaced.hint }}</span>
      </div>
    }
    @if (landingBox(); as box) {
      <div class="landing" [style.left.px]="box.x" [style.top.px]="box.y" [style.width.px]="box.width" [style.height.px]="box.height">
        <span class="hint">{{ hint() }}</span>
      </div>
      <svg class="guides" aria-hidden="true">
        @for (guide of guides(); track $index) {
          <g [class.distance]="guide.distance">
            <line class="shadow" [attr.x1]="guide.x1" [attr.y1]="guide.y1" [attr.x2]="guide.x2" [attr.y2]="guide.y2" />
            <line [attr.x1]="guide.x1" [attr.y1]="guide.y1" [attr.x2]="guide.x2" [attr.y2]="guide.y2" />
          </g>
        }
      </svg>
    }
    <span id="cx-tile-layer-keys" class="cx-visually-hidden">
      Arrow keys move the selected tiles, with Shift by one cell of the grid. Delete removes them, Enter opens a container, Escape leaves it.
    </span>
    <span class="cx-visually-hidden" aria-live="polite">{{ said() }}</span>
  `,
  styles: `
    :host {
      position: relative;
      outline: none;
      cursor: default;
      touch-action: none;
      user-select: none;
    }

    :host > div,
    .guides {
      position: absolute;
      box-sizing: border-box;
      pointer-events: none;
    }

    .field.nested {
      outline: 1px dashed rgb(255 255 255 / 0.55);
      outline-offset: 2px;
      box-shadow: 0 0 0 2px rgb(0 0 0 / 0.35);
    }

    /* Faint while the design is looked at, and there when a tile is placed by it. */
    .grid {
      width: 100%;
      height: 100%;
      background-image:
        linear-gradient(to right, rgb(150 165 190 / 0.5) 1px, transparent 1px),
        linear-gradient(to bottom, rgb(150 165 190 / 0.5) 1px, transparent 1px);
      opacity: 0.35;
    }

    :host(.dragging) .grid {
      opacity: 1;
    }

    /* What marks a tile lies around it: one without padding has its texts up to its edge, and they would look cut off. */
    .hovered {
      outline: 1px solid rgb(255 255 255 / 0.75);
      box-shadow: 0 0 0 2px rgb(0 0 0 / 0.35);
    }

    .selected {
      outline: 2px solid #0271f9;
      box-shadow: 0 0 0 3px rgb(255 255 255 / 0.85);
    }

    .selected.locked,
    .selected.too {
      outline-style: dashed;
    }

    :host(:focus-visible) .selected {
      box-shadow:
        0 0 0 3px #fff,
        0 0 0 6px rgb(2 113 249 / 0.45);
    }

    .handle {
      position: absolute;
      border: 2px solid #fff;
      border-radius: 4px;
      background: #0271f9;
      box-shadow: 0 0 0 1px rgb(0 0 0 / 0.35);
      pointer-events: auto;
    }

    /* A tile may be a few pixels high: what can be grasped is larger than what is seen. */
    .handle::after {
      content: '';
      position: absolute;
      inset: -6px;
    }

    .handle.width {
      top: calc(50% - 8px);
      right: -9px;
      width: 10px;
      height: 16px;
      cursor: ew-resize;
    }

    .handle.height {
      bottom: -9px;
      left: calc(50% - 8px);
      width: 16px;
      height: 10px;
      cursor: ns-resize;
    }

    .landing {
      border: 2px solid #8ee53f;
      background: rgb(142 229 63 / 0.16);
      box-shadow: 0 0 0 1px rgb(0 0 0 / 0.5);
    }

    .hint {
      position: absolute;
      bottom: calc(100% + 6px);
      left: -2px;
      padding: 2px 6px;
      border-radius: 4px;
      background: rgb(10 13 18 / 0.88);
      color: #fff;
      font-size: 11px;
      font-variant-numeric: tabular-nums;
      white-space: nowrap;
    }

    .guides {
      inset: 0;
      width: 100%;
      height: 100%;
      overflow: visible;
    }

    .guides line {
      stroke: #ff3d8b;
      stroke-width: 1;
      stroke-dasharray: 4 3;
    }

    .guides .distance line {
      stroke-width: 2;
      stroke-dasharray: none;
    }

    .guides line.shadow {
      stroke: rgb(0 0 0 / 0.55);
      stroke-width: 3;
      stroke-dasharray: none;
    }
  `,
})
export class TileLayer {
  protected readonly store = inject(OverlayEditorStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  /** How large the design is drawn. */
  readonly geometry = input.required<StageGeometry>();

  /** CSS pixels per unit of the design. */
  private readonly unit = computed(() => this.geometry().unit * (this.store.document()?.scale ?? 1));
  private readonly origin = computed(() => this.originOf(this.store.level()));

  /** What the level being edited covers: the design, or the inside of a container. */
  protected readonly field = computed(() => {
    const document = this.store.document();
    const container = this.store.way().at(-1);
    const { x, y } = this.origin();

    if (!document) {
      return null;
    }

    return this.box(
      container
        ? { x, y, width: container.bounds.width - 2 * (x - container.bounds.x), height: container.bounds.height - 2 * (y - container.bounds.y) }
        : { x: 0, y: 0, width: document.width, height: document.canvasHeight },
    );
  });

  /** The cell of the grid in CSS pixels; of a fine one only every few lines. */
  protected readonly cell = computed(() => {
    const document = this.store.document();
    const cell = (document?.gridSize ?? 0) * this.unit();

    return document?.showGrid && cell > 0 ? cell * Math.ceil(FINEST_GRID_PIXELS / cell) : null;
  });

  protected readonly hovered = signal<string | null>(null);
  protected readonly hoveredBox = computed(() => {
    const tile = this.store.tiles().find(({ path }) => path === this.hovered());

    return tile && tile !== this.store.selected() && this.landing() === null ? this.box(tile.bounds) : null;
  });

  protected readonly selectedBox = computed(() => {
    const tile = this.store.selected();

    return tile && this.box(tile.bounds);
  });

  /** The tiles that are selected beside that one. */
  protected readonly otherBoxes = computed(() =>
    this.store
      .selection()
      .filter((tile) => tile !== this.store.selected())
      .map(({ bounds }) => this.box(bounds)),
  );

  /** Where the tile in the hand lands; null while none is. */
  protected readonly landing = signal<OverlaySnapDto | null>(null);

  /** The level it lands in: the one being edited, or a container of it. */
  private readonly landingLevel = signal('');
  private gesture: Gesture | null = null;

  /**
   * What was done after a tile was let go and before the design has it, in that order. The answer brings the new places and
   * says what is selected, so all of it waits for that.
   */
  private later: (() => void)[] = [];

  /** The tile that takes what is brought, in place of what it has. */
  private readonly replaced = signal<{ readonly path: string; readonly hint: string } | null>(null);
  protected readonly replacedBox = computed(() => {
    const replaced = this.replaced();
    const tile = replaced && tileAt(this.store.session()?.tiles ?? [], replaced.path);

    return tile && { box: this.box(tile.bounds), hint: replaced.hint };
  });

  protected readonly landingBox = computed(() => {
    const landing = this.landing();
    const { x, y } = this.originOf(this.landingLevel());

    return landing && this.box({ ...landing.frame, x: landing.frame.x + x, y: landing.frame.y + y });
  });

  protected readonly guides = computed<readonly OverlayGuideDto[]>(() => {
    const unit = this.unit();
    const { x, y } = this.originOf(this.landingLevel());

    // On the middle of a pixel, where a line of one pixel stays one pixel wide.
    const at = (length: number, from: number) => Math.floor((length + from) * unit) + 0.5;

    return (this.landing()?.guides ?? []).map((guide) => ({ ...guide, x1: at(guide.x1, x), y1: at(guide.y1, y), x2: at(guide.x2, x), y2: at(guide.y2, y) }));
  });

  protected readonly hint = computed(() => {
    const frame = this.landing()?.frame;

    if (!frame) {
      return '';
    }

    if (this.gesture?.wanted.parent !== undefined) {
      return `Into "${tileName(tileAt(this.store.session()?.tiles ?? [], this.landingLevel())!)}"`;
    }

    return this.gesture?.kind === 'move' || this.gesture?.kind === 'add' ? `${shown(frame.x)}, ${shown(frame.y)}` : `${shown(frame.width)} × ${shown(frame.height)}`;
  });

  /** For a screen reader: the tile and where it lies. */
  protected readonly said = computed(() => {
    const tile = this.store.selected();

    if (this.store.several()) {
      return `${this.store.selection().length} tiles selected`;
    }

    return tile ? `${tileName(tile)}, ${shown(tile.frame.x)}, ${shown(tile.frame.y)}` : '';
  });

  /** Arrow keys that came while an edit was on its way. */
  private pending: { x: number; y: number } | null = null;

  /** The tiles the arrow keys moved last, and the revision that left: going on from there is the same step. */
  private nudged: { readonly paths: string; readonly revision: number } | null = null;

  /** Puts a tile back that is in the hand; says whether one was, so that Escape does nothing else then. */
  cancel(): boolean {
    return this.gesture?.dropped ? false : this.finish();
  }

  /**
   * Shows where something new lands. Outside the picture's box it lands nowhere.
   *
   * @returns Whether it is over the box.
   */
  carry(guest: Guest, at: Pointer): boolean {
    const box = (this.host.parentElement ?? this.host).getBoundingClientRect();

    if (this.gesture?.dropped || (this.gesture && this.gesture.kind !== 'add')) {
      return false;
    }

    if (at.clientX < box.left || at.clientX > box.right || at.clientY < box.top || at.clientY > box.bottom || this.store.levelLocked()) {
      this.cancel();

      return false;
    }

    const { left, top } = this.host.getBoundingClientRect();
    const x = (at.clientX - left) / this.unit();
    const y = (at.clientY - top) / this.unit();
    const below = hit(this.store.tiles(), x, y);
    const gesture = (this.gesture ??= {
      kind: 'add',
      path: this.store.level(),
      paths: [],
      tile: guest.tile,
      from: { x: 0, y: 0, width: 0, height: 0 },
      startX: 0,
      startY: 0,
      pointerId: -1,
      dragging: true,
      dropped: false,
      wanted: { frame: { x: 0, y: 0, width: 0, height: 0 }, copy: false, free: false },
      asking: null,
      stale: false,
    });

    if (below && !below.locked && guest.replaces && takes(below.kind, guest.replaces)) {
      this.replaced.set({ path: below.path, hint: guest.replaces === 'picture' ? 'In place of this picture' : `${tileName(below)} reads it` });
      this.landing.set(null);

      return true;
    }

    const level = below?.kind === 'container' && !below.locked ? below.path : this.store.level();
    const origin = this.originOf(level);

    this.replaced.set(null);
    gesture.path = level;
    this.want(gesture, { frame: { x: x - origin.x, y: y - origin.y, width: 0, height: 0 }, copy: false, free: at.altKey });

    return true;
  }

  /**
   * What was carried is let go where it was last.
   *
   * @param made The tile, where it takes a moment to make: a picture is read once it is dropped.
   * @returns Whether it became part of the design.
   */
  async release(guest: Guest, made?: Promise<OverlayNewTileDto>): Promise<boolean> {
    const gesture = this.gesture;

    if (gesture?.kind !== 'add' || gesture.dropped) {
      return false;
    }

    gesture.dropped = true;

    try {
      const tile = (await made) ?? guest.tile;
      const replaced = this.replaced();

      if (replaced) {
        return await this.store.edit([
          guest.replaces === 'picture'
            ? { op: 'updateTile', path: replaced.path, values: { dataUri: tile.dataUri } }
            : { op: 'bindTile', path: replaced.path, tile },
        ]);
      }

      while (gesture.asking) {
        await gesture.asking;
      }

      const landing = this.landing();

      return landing !== null && (await this.store.edit([{ op: 'addTile', path: this.landingLevel(), tile, frame: landing.frame }]));
    } finally {
      if (this.gesture === gesture) {
        this.finish();
      }
    }
  }

  private finish(): boolean {
    const gesture = this.gesture;

    this.gesture = null;
    this.landing.set(null);
    this.replaced.set(null);
    this.store.levelBelow.set(null);

    if (gesture && this.host.hasPointerCapture?.(gesture.pointerId)) {
      this.host.releasePointerCapture(gesture.pointerId);
    }

    const later = this.later;

    this.later = [];
    later.forEach((act) => act());

    return gesture?.dragging === true;
  }

  protected press(event: PointerEvent): void {
    if (event.button !== 0) {
      return;
    }

    if (this.gesture) {
      if (this.gesture.dropped) {
        this.later.push(() => this.press(event));
        this.capture(event.pointerId);
      }

      return;
    }

    const handle = (event.target as HTMLElement).dataset['handle'] as 'width' | 'height' | undefined;
    const tile = handle ? this.store.selected() : this.tileUnder(event);

    if (!tile) {
      return;
    }

    if (handle) {
      this.begin(event, { kind: handle, path: tile.path, paths: [], from: tile.frame });

      return;
    }

    // Whether the press becomes a drag shows later. Until then all that is selected may go along, or leave a copy with Ctrl.
    const among = this.store.several() && this.store.selection().includes(tile);
    const click = event.ctrlKey ? () => this.store.toggle(tile.path) : among ? () => this.store.select(tile.path) : undefined;

    if (!click) {
      this.store.select(tile.path);
    }

    const moved = among ? this.store.selection() : [tile];

    if (this.store.levelLocked() || moved.some(({ locked }) => locked)) {
      click?.();
    } else {
      this.begin(event, {
        kind: 'move',
        path: tile.path,
        paths: among ? this.store.paths() : [tile.path],
        from: around(moved.map(({ frame }) => frame)),
        ...(click ? { click } : {}),
      });
    }
  }

  private begin(event: PointerEvent, what: Pick<Gesture, 'kind' | 'path' | 'paths' | 'from' | 'click'>): void {
    this.gesture = {
      ...what,
      startX: event.clientX,
      startY: event.clientY,
      pointerId: event.pointerId,
      dragging: false,
      dropped: false,
      wanted: { frame: what.from, copy: false, free: false },
      asking: null,
      stale: false,
    };
    this.capture(event.pointerId);
  }

  private capture(pointer: number): void {
    try {
      this.host.setPointerCapture?.(pointer);
    } catch {
      // A finger that is gone again by the time its press has its turn.
    }
  }

  protected move(event: PointerEvent): void {
    const gesture = this.gesture;

    if (!gesture) {
      this.hovered.set(this.tileUnder(event)?.path ?? null);

      return;
    }

    if (gesture.dropped) {
      if (this.later.length > 0) {
        this.later.push(() => this.move(event));
      }

      return;
    }

    const dx = event.clientX - gesture.startX;
    const dy = event.clientY - gesture.startY;

    if (!gesture.dragging && Math.hypot(dx, dy) < DRAG_PIXELS) {
      return;
    }

    const { from, kind } = gesture;
    const x = dx / this.unit();
    const y = dy / this.unit();

    if (!gesture.dragging && gesture.paths.length === 1) {
      // With Ctrl the press did not select it.
      this.store.select(gesture.path);
    }

    gesture.dragging = true;

    if (kind !== 'move') {
      const frame = kind === 'width' ? { ...from, width: from.width + x } : { ...from, height: from.height + y };

      this.want(gesture, { frame, copy: false, free: event.altKey });

      return;
    }

    this.store.levelBelow.set(levelAt(event, this.store.level()));

    if (this.store.levelBelow() !== null) {
      this.landing.set(null);

      return;
    }

    const below = this.tileUnder(event);
    const parent = below?.kind === 'container' && !below.locked && !gesture.paths.includes(below.path) ? below.path : undefined;
    const here = this.origin();
    const there = parent === undefined ? here : this.originOf(parent);

    this.want(gesture, {
      frame: { ...from, x: from.x + x + here.x - there.x, y: from.y + y + here.y - there.y },
      ...(parent === undefined ? {} : { parent }),
      copy: event.ctrlKey,
      free: event.altKey,
    });
  }

  protected async drop(event: PointerEvent): Promise<void> {
    const gesture = this.gesture;

    if (this.later.length > 0) {
      this.later.push(() => void this.drop(event));

      return;
    }

    if (!gesture || event.pointerId !== gesture.pointerId) {
      return;
    }

    if (!gesture.dragging) {
      this.finish();
      gesture.click?.();

      return;
    }

    gesture.dropped = true;

    const outer = this.store.levelBelow();

    if (outer !== null) {
      await this.store.edit([{ op: 'moveTile', paths: gesture.paths, parent: outer, copy: event.ctrlKey }]);
      this.finish();

      return;
    }

    // What the pointer said last counts, also where the answer is not there yet.
    while (gesture.asking) {
      await gesture.asking;
    }

    const landing = this.landing();

    const { parent, copy } = gesture.wanted;

    if (this.gesture === gesture && landing && (parent !== undefined || !sameFrame(landing.frame, gesture.from))) {
      const { frame } = landing;

      await this.store.edit([
        parent !== undefined
          ? { op: 'moveTile', paths: gesture.paths, parent, frame, copy }
          : gesture.paths.length > 1
            ? { op: 'placeTile', paths: gesture.paths, frame, copy }
            : { op: 'placeTile', path: gesture.path, frame, copy, ...this.store.keeping(gesture.path) },
      ]);
    }

    if (this.gesture === gesture) {
      this.finish();
    }
  }

  /** The pointer is gone, as when a finger becomes a gesture of the window. */
  protected lose(): void {
    if (this.later.length > 0) {
      this.later.push(() => this.cancel());
    } else {
      this.cancel();
    }
  }

  protected enter(event: MouseEvent): void {
    if (this.gesture?.dropped) {
      this.later.push(() => this.enter(event));

      return;
    }

    const tile = this.tileUnder(event);

    if (tile?.kind === 'container') {
      this.store.enter(tile.path);
    }
  }

  protected key(event: KeyboardEvent): void {
    const step = event.shiftKey ? Math.max(1, this.store.document()?.gridSize ?? 1) : 1;
    const arrows: Readonly<Record<string, readonly [number, number]>> = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] };
    const selected = this.store.selected();

    if (event.ctrlKey || event.altKey || event.metaKey) {
      return;
    }

    if (this.gesture) {
      if (this.gesture.dropped && (event.key in arrows || event.key === 'Delete' || event.key === 'Enter')) {
        event.preventDefault();
        this.later.push(() => this.key(event));
      }

      return;
    }

    if (event.key in arrows) {
      event.preventDefault();
      void this.nudge(...arrows[event.key]);
    } else if (event.key === 'Delete' && selected) {
      event.preventDefault();
      void this.store.edit([{ op: 'removeTile', paths: this.store.paths() }]);
    } else if (event.key === 'Enter' && selected?.kind === 'container') {
      event.preventDefault();
      this.store.enter(selected.path);
    }
  }

  /** Ctrl and Alt count while a tile is in the hand, also when the pointer rests. */
  protected modifier(event: KeyboardEvent): void {
    const gesture = this.gesture;

    if (!gesture?.dragging || gesture.dropped || (event.key !== 'Control' && event.key !== 'Alt')) {
      return;
    }

    // Alt alone would open the window's menu when it is let go.
    event.preventDefault();

    const down = event.type === 'keydown';
    const wanted = {
      ...gesture.wanted,
      copy: event.key === 'Control' ? down && gesture.kind === 'move' : gesture.wanted.copy,
      free: event.key === 'Alt' ? down : gesture.wanted.free,
    };

    if (wanted.copy !== gesture.wanted.copy || wanted.free !== gesture.wanted.free) {
      this.want(gesture, wanted);
    }
  }

  private want(gesture: Gesture, wanted: Gesture['wanted']): void {
    gesture.wanted = wanted;

    if (gesture.asking) {
      gesture.stale = true;

      return;
    }

    gesture.asking = this.ask(gesture).finally(() => {
      gesture.asking = null;

      if (gesture.stale && this.gesture === gesture) {
        gesture.stale = false;
        this.want(gesture, gesture.wanted);
      }
    });
  }

  private async ask(gesture: Gesture): Promise<void> {
    const { path, paths } = gesture;
    const { parent } = gesture.wanted;
    const landing = await this.store.snap({
      path,
      gesture: gesture.kind,
      frame: gesture.wanted.frame,
      tolerance: CATCH_PIXELS / this.unit(),
      free: gesture.wanted.free || !this.store.snapToTiles(),
      copy: gesture.wanted.copy,
      ...(gesture.tile ? { tile: gesture.tile } : {}),
      ...(paths.length > 1 ? { paths } : {}),
      ...(parent === undefined ? {} : { parent }),
      ...(gesture.kind === 'width' || gesture.kind === 'height' ? this.store.keeping(path) : {}),
    });

    if (this.gesture !== gesture || this.replaced() || this.store.levelBelow() !== null) {
      return;
    }

    if (landing) {
      this.landingLevel.set(gesture.kind === 'add' ? path : (parent ?? this.store.level()));
      this.landing.set(landing);
    } else {
      this.finish();
    }
  }

  private async nudge(x: number, y: number): Promise<void> {
    if (this.pending) {
      this.pending = { x: this.pending.x + x, y: this.pending.y + y };

      return;
    }

    for (this.pending = { x, y }; this.pending.x !== 0 || this.pending.y !== 0; ) {
      const paths = this.store.paths();
      const step = this.pending;

      this.pending = { x: 0, y: 0 };

      if (paths.length === 0) {
        break;
      }

      const continues = this.nudged?.paths === paths.join() && this.nudged.revision === this.store.session()?.revision;

      if (!(await this.store.edit([{ op: 'nudge', paths, ...step }], continues))) {
        break;
      }

      this.nudged = { paths: paths.join(), revision: this.store.session()?.revision ?? -1 };
    }

    this.pending = null;
  }

  private tileUnder(event: MouseEvent) {
    const { left, top } = this.host.getBoundingClientRect();

    return hit(this.store.tiles(), (event.clientX - left) / this.unit(), (event.clientY - top) / this.unit());
  }

  private originOf(level: string): { readonly x: number; readonly y: number } {
    return originOf(this.store.session()?.tiles ?? [], level, this.store.document()?.padding ?? 0);
  }

  private box({ x, y, width, height }: Frame): Frame {
    const unit = this.unit();

    return { x: x * unit, y: y * unit, width: width * unit, height: height * unit };
  }
}

/** The level around the one being edited that the pointer is at, in the way above the list of tiles. */
function levelAt({ clientX, clientY }: Pointer, level: string): string | null {
  const step = level === '' ? null : document.elementFromPoint?.(clientX, clientY)?.closest<HTMLElement>('[data-level]');

  return step?.dataset['level'] ?? null;
}

/** Whether a tile of that kind takes what is brought in place of what it has. */
function takes(kind: string, brought: 'number' | 'text' | 'picture'): boolean {
  return brought === 'picture' ? kind === 'image' : kind === 'metric' || (brought === 'number' && (kind === 'bar' || kind === 'gauge'));
}
