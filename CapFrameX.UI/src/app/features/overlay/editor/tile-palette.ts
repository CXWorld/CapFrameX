import { Dialog } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, output, signal, viewChild } from '@angular/core';

import { OverlayNewTileDto, OverlaySourceDto, OverlaySourceGroupDto } from '../../../data-access/overlay-editor-client';
import { Icon } from '../../../ui/icon/icon';
import { SearchField } from '../../../ui/search-field/search-field';
import { OverlayEditorStore } from './editor-store';
import { askOther } from './other-overlay-dialog';
import { PICTURE_TYPES, PictureError, readPicture } from './picture';
import { noteOf } from './reading-picker';
import { kindIcon, kindName } from './tiles';

/** Something to add. */
export interface PaletteItem {
  readonly id: string;
  readonly name: string;
  readonly tile: OverlayNewTileDto;
  readonly icon?: string;

  /** What stands at the end of its row. */
  readonly note?: string;

  /** What a search finds it by beside its name and its section, where that is not the note. */
  readonly words?: string;

  /** Whether it is a reading, and may be dropped on a tile that shows one. */
  readonly reading?: 'number' | 'text';
  readonly available: boolean;
}

export interface PaletteSection {
  readonly title: string;
  readonly items: readonly PaletteItem[];

  /** Whether its items are buttons beside each other, and not rows. */
  readonly blocks?: boolean;
}

/** An item that is being dragged, and where it is. */
export interface Carried {
  readonly item: PaletteItem;
  readonly at: PointerEvent;
}

/** How far the pointer moves before it drags. */
const DRAG_PIXELS = 4;

const KINDS = ['metric', 'bar', 'gauge', 'chart', 'text', 'icon', 'image', 'container', 'runHistory'];

const READY_MADE: readonly (readonly [kind: string, name: string, icon: string])[] = [
  ['stutterCharts', 'Stutter charts', 'chart-line'],
  ['cfxBanner', 'CapFrameX banner', 'photo'],
  ['cfxLogo', 'CapFrameX logo', 'photo'],
  ['ryzen5Badge', 'Ryzen 5', 'cpu'],
  ['ryzen7Badge', 'Ryzen 7', 'cpu'],
  ['ryzen9Badge', 'Ryzen 9', 'cpu'],
];

/** What there is to add, as it stands in the palette. */
export function paletteOf(sources: readonly OverlaySourceDto[], groups: readonly OverlaySourceGroupDto[]): readonly PaletteSection[] {
  const has = (key: string) => sources.some((source) => source.key === key && source.available);

  // A bar and a gauge show a share of something; the frame rate, the first reading there is, is none.
  const share = has('gpuLoad') ? 'gpuLoad' : has('cpuLoad') ? 'cpuLoad' : undefined;
  const readings = new Map<string, PaletteItem[]>();

  for (const source of sources) {
    const title = source.device ?? source.category;

    readings.set(title, [
      ...(readings.get(title) ?? []),
      {
        id: source.key,
        name: source.name,
        tile: { kind: 'metric', key: source.key },
        note: noteOf(source, sources),
        words: `${source.category} ${source.unit}`,
        reading: source.isText ? 'text' : 'number',
        available: source.available,
      },
    ]);
  }

  return [
    {
      title: 'Tiles',
      blocks: true,
      items: KINDS.map((kind) => ({
        id: kind,
        name: kindName(kind),
        icon: kindIcon(kind),
        tile: (kind === 'bar' || kind === 'gauge') && share ? { kind, key: share } : { kind },
        available: true,
      })),
    },
    {
      title: 'Ready-made',
      blocks: true,
      items: READY_MADE.map(([kind, name, icon]) => ({ id: kind, name, icon, tile: { kind }, available: true })),
    },
    {
      title: 'All cores in one tile',
      items: groups.map((group) => ({
        id: group.key,
        name: capitalized(group.name.replace(/^CPU /, '')),
        tile: { kind: 'group', key: group.key },
        note: `${group.members.length} × ${group.unit}`,
        available: true,
      })),
    },
    ...[...readings].map(([title, items]) => ({ title, items })),
  ].filter(({ items }) => items.length > 0);
}

const capitalized = (name: string) => name.charAt(0).toUpperCase() + name.slice(1);

/** The sections with what a search finds: every word, in whatever order, in the name, the section or the unit. */
export function matching(sections: readonly PaletteSection[], search: string): readonly PaletteSection[] {
  const words = search.toLowerCase().split(/\s+/).filter(Boolean);

  return sections
    .map((section) => ({
      ...section,
      items: section.items.filter((item) => {
        const text = `${item.name} ${section.title} ${item.words ?? item.note ?? ''}`.toLowerCase();

        return words.every((word) => text.includes(word));
      }),
    }))
    .filter(({ items }) => items.length > 0);
}

/**
 * What can be added to a design: tiles, ready-made ones, and everything this PC can read.
 *
 * A click puts it to the first free place of the level being edited. Dragged into the picture it lands where its
 * outline is, in the container below it, or, a reading on a tile that shows one, in place of what the tile read.
 */
@Component({
  selector: 'cx-tile-palette',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, SearchField],
  host: { class: 'cx-tile-palette' },
  template: `
    <cx-search-field [(value)]="search" placeholder="Search tiles and readings" />

    <div class="sections">
      @for (section of sections(); track section.title) {
        <details [open]="search() !== '' || open.includes(section.title)">
          <summary>
            {{ section.title }}
            <span>{{ section.items.length }}</span>
          </summary>
          <div [class.blocks]="section.blocks" [class.rows]="!section.blocks">
            @for (item of section.items; track item.id) {
              <button
                type="button"
                class="item"
                [class.held]="held()?.item === item"
                [attr.aria-disabled]="item.available && !store.levelLocked() ? null : 'true'"
                [title]="item.available ? item.name + ': click to add, or drag it into the picture' : 'Nothing on this PC reads it'"
                (pointerdown)="press(item, $event)"
                (pointermove)="move($event)"
                (pointerup)="release($event)"
                (pointercancel)="abandon()"
                (click)="add(item)"
              >
                @if (item.icon) {
                  <cx-icon [name]="item.icon" [size]="17" />
                }
                <span class="name">{{ item.name }}</span>
                @if (item.note) {
                  <span class="unit">{{ item.note }}</span>
                }
              </button>
            }
          </div>
        </details>
      } @empty {
        <p class="note">Nothing is called that.</p>
      }
      @if (store.sources() === null) {
        <p class="note">Looking for the readings of this PC…</p>
      }
    </div>

    <button #others type="button" class="cx-button others" (click)="takeFromOther(others)">From another overlay…</button>

    <input #file class="file" type="file" [accept]="types" tabindex="-1" aria-hidden="true" (change)="choose(file)" />

    @if (ghost(); as ghost) {
      <span class="ghost" aria-hidden="true" [style.left.px]="ghost.x + 14" [style.top.px]="ghost.y + 12">{{ ghost.name }}</span>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-3);
      min-height: 0;
    }

    .sections {
      flex: 1;
      min-height: 0;
      overflow-y: auto;
      padding-bottom: var(--cx-space-5);
      scrollbar-width: thin;
    }

    summary {
      padding: 6px var(--cx-space-2);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      cursor: pointer;
    }

    summary span {
      margin-left: 4px;
      font-weight: 400;
    }

    .blocks {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 4px;
      padding: 2px 0 6px;
    }

    .item {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      width: 100%;
      min-width: 0;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      background: transparent;
      color: var(--cx-text);
      font: inherit;
      font-size: var(--cx-text-12);
      text-align: left;
      cursor: grab;
      /* A finger scrolls the list up and down, and drags to the side. */
      touch-action: pan-y;
      user-select: none;
    }

    .rows .item {
      padding: 4px 8px;
    }

    .blocks .item {
      flex-direction: column;
      gap: 4px;
      justify-content: center;
      min-height: 52px;
      padding: 6px 2px;
      border-color: var(--cx-line);
      background: var(--cx-card-bg);
      font-size: var(--cx-text-11);
      text-align: center;
    }

    .blocks .name {
      line-height: 1.2;
      white-space: normal;
    }

    .blocks cx-icon {
      color: var(--cx-text-muted);
    }

    .item:hover {
      background: var(--cx-hover-strong);
    }

    .item.held {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .item[aria-disabled='true'] {
      color: var(--cx-text-faint);
      cursor: default;
    }

    .item[aria-disabled='true']:hover {
      background: transparent;
    }

    .name {
      flex: 1;
      max-width: 100%;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .blocks .name {
      flex: none;
    }

    .unit {
      flex: none;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .note {
      padding: var(--cx-space-4) var(--cx-space-2);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .others {
      flex: none;
      justify-content: center;
      margin-bottom: var(--cx-space-4);
    }

    .file {
      display: none;
    }

    .ghost {
      position: fixed;
      z-index: 1000;
      max-width: 220px;
      padding: 4px 8px;
      border-radius: 5px;
      background: var(--cx-bg-raised);
      box-shadow: 0 4px 14px rgb(0 0 0 / 0.35);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      pointer-events: none;
    }
  `,
})
export class TilePalette {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly types = PICTURE_TYPES;
  private readonly dialog = inject(Dialog);

  /** An item moves with the pointer. */
  readonly carried = output<Carried>();

  /** It was let go where the pointer is. */
  readonly released = output<Carried>();

  /** It goes back to where it came from. */
  readonly abandoned = output<void>();

  protected readonly search = signal('');
  protected readonly open = ['Tiles', 'Ready-made', 'Frames'];

  private readonly all = computed(() => paletteOf(this.store.sources() ?? [], this.store.groups()));
  protected readonly sections = computed(() => matching(this.all(), this.search()));

  protected readonly held = signal<{ readonly item: PaletteItem; readonly x: number; readonly y: number; readonly dragging: boolean } | null>(null);
  protected readonly ghost = computed(() => {
    const held = this.held();

    return held?.dragging ? { x: held.x, y: held.y, name: held.item.name } : null;
  });

  private readonly file = viewChild.required<ElementRef<HTMLInputElement>>('file');

  /** The click that ends a drag adds nothing. */
  private dragged = false;

  protected press(item: PaletteItem, event: PointerEvent): void {
    this.dragged = false;

    if (event.button === 0 && this.usable(item)) {
      // At once: a quick pointer has left the button with its first move.
      (event.currentTarget as HTMLElement).setPointerCapture?.(event.pointerId);
      this.held.set({ item, x: event.clientX, y: event.clientY, dragging: false });
    }
  }

  protected move(event: PointerEvent): void {
    const held = this.held();

    if (!held) {
      return;
    }

    if (!held.dragging) {
      if (Math.hypot(event.clientX - held.x, event.clientY - held.y) < DRAG_PIXELS) {
        return;
      }

      window.addEventListener('keydown', this.escape, true);
      this.dragged = true;
    }

    this.held.set({ item: held.item, x: event.clientX, y: event.clientY, dragging: true });
    this.carried.emit({ item: held.item, at: event });
  }

  protected release(event: PointerEvent): void {
    const held = this.held();

    this.letGo();

    if (held?.dragging) {
      this.released.emit({ item: held.item, at: event });
    }
  }

  protected abandon(): void {
    const dragging = this.held()?.dragging === true;

    this.letGo();

    if (dragging) {
      this.abandoned.emit();
    }
  }

  protected add(item: PaletteItem): void {
    if (this.dragged || !this.usable(item)) {
      this.dragged = false;

      return;
    }

    if (item.tile.kind === 'image') {
      this.file().nativeElement.click();
    } else {
      void this.store.add(item.tile);
    }
  }

  protected async takeFromOther(button: HTMLElement): Promise<void> {
    const { profileId } = this.store.session()!;

    await askOther(this.dialog, {
      profileId,
      returnFocusTo: button,
      submit: async (profile, parts) => {
        if (await this.store.edit([{ op: 'mergeProfile', profile, ...(parts ? { parts } : {}) }])) {
          return null;
        }

        // The dialog says it, and nobody has to read it again behind it.
        const reason = this.store.problem();

        this.store.problem.set(null);

        return reason ?? 'The service did not add them.';
      },
    });
  }

  /** A picture is chosen before there is a tile for it. */
  protected async choose(field: HTMLInputElement): Promise<void> {
    const file = field.files?.[0];

    // The same file again is a choice too.
    field.value = '';

    if (file) {
      try {
        await this.store.add({ kind: 'image', dataUri: await readPicture(file) });
      } catch (failure) {
        if (!(failure instanceof PictureError)) {
          throw failure;
        }

        this.store.problem.set(failure.message);
      }
    }
  }

  private usable(item: PaletteItem): boolean {
    return item.available && !this.store.levelLocked();
  }

  private letGo(): void {
    this.held.set(null);
    window.removeEventListener('keydown', this.escape, true);
  }

  /** Before the editor gets the key, which would leave the container. */
  private readonly escape = (event: KeyboardEvent): void => {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.abandon();
    }
  };
}
